# 实现可行性评审：钉死当前锅并连做 N 次

**日期**：2026-12-21  
**角色**：code-reviewer（对照现有代码，不改设计、不实现）  
**设计**：`docs/superpowers/specs/2026-12-21-pot-chain-cook-design.md`  
**结论**：中方案可以落在当前架构上（队列内存态、`StartWant.QueuedPot`、document 捕获点击、`sendAction` busy 都已经对口），但有 **4 个 blocker**。不补这些契约就会出现「队头无法移除 / 留料和下标错位 / 跳过队头时删错任务 / 一锅多道钉死被搬两次料」。签名连锁本身可编译地改完，不是可行性障碍。

---

## 总览

设计把 `CookQueue` 从 `IReadOnlyList<int>` 升级为任务列表，是对的：现有排队、留料、20 格、关界面自动开灶已经共用这一套。`Kitchen.Stock` 本来就不含锅内物（灶被 `IsSetApart` 跳过），`ExtraCopies` 按锅外库存算是自然成立的。

必须先钉死的不是「要不要改类型」，而是 **两个下标空间** 和 **Consume 删哪一条**：

| 空间 | 现在代码里是什么 | 设计想要什么 |
| --- | --- | --- |
| 任务行 | `queue.For(stove)` 的下标 = 一条 recipeId | 队列页一行 = 一个 `QueueJob`（钉死 x4 仍一行） |
| 锅序 | 同上，一条 Id 就是一锅 | `Reservation` 按 `Count` 展开成 Occupied 个 takes |

现有代码这两个空间是同一个。设计把它们拆开了，但没给命名 API。`WriteQueueCovered`、`NextDishes`、`Take` 今天全靠「同一个 index / recipeId」。

---

## 1. CookQueue / StationExtras / OverlayPrint / PageScriptTests 签名连锁

改动面真实、集中、可预期。`QueueJob.Recipe` / `StationExtras.FromRecipeIds` 工厂能把测试噪音压下去，设计这点是对的。

### 连锁清单（编译期会一起碎）

| 位置 | 现在 | 设计后 |
| --- | --- | --- |
| `CookQueue` | `IReadOnlyDictionary<long, IReadOnlyList<int>>`（`CookQueue.cs:10`） | `IReadOnlyList<QueueJob>` |
| `For` / `Add` / `Remove` / `IsFull` | `For` 返回 int 列表；`IsFull` = `For.Count >= Limit`（`CookQueue.cs:16-22`） | `Occupied` = Σ `Count`；`Remove(recipeId)` 保留给 Press 取消菜谱任务 |
| `StationExtras.Queue` | `IReadOnlyList<int>`（`CookView.cs:16`）；`None` 用 `Array.Empty<int>()`（`:18`） | `IReadOnlyList<QueueJob>` |
| overlay `queue` | `WriteIds` 纯数字数组（`CookView.cs:64`） | 对象数组 `{ids, pinned, count}` |
| `queueFull` | `station.Queue.Count >= Limit`（`CookView.cs:66`） | 必须改成 Occupied，设计第 5 节写了 `IsFull`，**没点名这个 UI 字段** |
| `queueCovered` | `reserved.For(stove, index)` 与 `Queue.Count` 同一下标（`CookView.cs:217-224`） | 行下标 ≠ 锅序下标 |
| `OverlayPrint.AddQueue` | 只 mix stoveId + 条数 + 每个 int id（`OverlayPrint.cs:88-106`） | 必须计入 Pin 的 ItemId/Count 和任务 Count |
| `CookSession` 组 overlay | `_queue.For(stove.FurnitureId)` 直接塞进 `StationExtras`（`CookSession.cs:419`） | 类型一变这里跟 `CookWarmUp.cs:66,71` 一起改 |
| `PageScriptTests` | 大量 `new StationExtras(..., new[] { StirFry, PorkRice })` / `Array.Empty<int>()` / `Enumerable.Repeat(StirFry, Limit)`（约 `:466,:482,:511,:582,:590,:688,:710-711,:736`） | 全部改工厂；`queue.For` 不能再和 `int[]` 比 |

🟡 **queueFull 仍用任务条数会绕过 20 格**  
`CookView.cs:66` 和 `page.js:753`（`!overlay.queueFull` 才画「排队」）看的是列表长度。一条 `Count=20` 的钉死任务 `Queue.Count==1`，按钮还在；若 `IsFull` 已按 Occupied 拦住，只是 UI 撒谎；若 `IsFull` 也漏改，就能再 `Add` 出第 21 格。

**建议**：`queueFull`、`IsFull`、`Add`、`Prepend` 截断全部读 `Occupied`。`tabCounts.queue`（`page.js:548`）现在是 `(overlay.queue||[]).length`，钉死 x4 会显示「1」；若产品要占格，改成 Σ count，否则在队列行名称上的 `x{count}` 必须足够显眼。

🟡 **`OverlayPrint.AddQueue` 漏 Pin 会让钉死内容变了界面不刷新**  
设计第 5 节已经写了。指纹现在只 hash 每个 int（`OverlayPrint.cs:99`）。同一 `RecipeIds`、不同 ItemId 的钉死，print 不变，`SendOverlay` 在 `CookSession.cs:415` 直接 return。实现时把 Pin 的 ItemId/Count、任务 Count、以及 `ids` 序列都 mix 进去。

💭 **工厂别只方便测试**  
`CookQueue.Add(stove, recipeId)` 应继续返回「一条 Count=1、Pin=null 的菜谱任务」，这样 `CookQueueTests` / `CookRunTests` 的排队路径还能一行改完。不要让每个测试手写 `new QueueJob(...)`。

---

## 2. page.js：cookBtn / pressStart / sendAction busy / FakePage 拦截

这条链路 **产品侧可落地**，测试侧 FakePage 差了一截。设计已经允许「拦截测不了就退化为命令+overlay」，但生产路径仍依赖捕获阶段。

### 现有代码对得上的部分

- 找按钮：`pressStart` 已经是 `doc.getElementById('cookBtn')` 然后 `cook.click()`（`page.js:1228-1237`）。N=1 不碰它，与设计一致。
- 插入点：次数器应跟 `drawRepeat` 一样进 `.action-buttons`（`page.js:1206-1211`）。CSS 已有 `.action-buttons>.ch-btn2{flex:0 0 auto}`（`page.js:222`）。
- busy：`sendAction` 一发就 `isBusy=true`（`page.js:69-76`），`status()` 清掉（`:141-143`）。C# 必须走 `CookPage.Status`（`CookPage.cs:44-48`），只 `Toast` 不解 busy，按钮会卡 5 秒。
- 捕获委托已经存在：`delegate(doc)` 在 document 上 `click` capture（`page.js:385-397`）。N>1 拦截应加在这里（或同一 `__chDelegated` 里），不要每帧再绑。
- `station` 是模块级状态（`page.js:299`），可放 `lettingStart`、`chainN`。关界面走 `clearStation`（`:332`），**不会清 `station` 字段**；N 和 `lettingStart` 必须在 `overlay.show===false` 或灶切换时自己复位。

### 拦截时序（按设计是对的）

N>1 用户点 `#cookBtn` → capture 拦住 → `sendAction('chain|'+n)` → C# `PressChain` 快照锅、`Prepend`、`AskToStart(..., QueuedPot)` → `Status` 清 busy → overlay 带 start token → `pressStart` 里 `cook.click()`。`StartWant.QueuedPot`（`StartWant.cs:29-38`）已经要求锅非空、非烹饪、预览无黑暗料理，和「第 1 锅已经在锅里」对口。

🔴 **`unqueue|{index}` 复用 `TryId` 时，队头 `unqueue|0` 恒为 null**  
`PageCommand.Parse` 现在（`PageCommand.cs:66,75`）：

```
("unqueue", 2) when TryId(parts[1], out var recipeId) => new Unqueue(recipeId)
TryId => int.TryParse(...) && id > 0
```

设计明确 0-based。照现有 `TryId` 写，队列第一行点「移除」会被当成非法命令丢掉。`chain|n` 要求 `n>=2`，用 `TryId` 没问题；**index 必须另写 `TryIndex`（允许 0）**。`CookSession.Handle` 的 `Unqueue` 现在走 `PressQueue(recipeId, false)`（`CookSession.cs:309-311,318-327`），队列页改下标后不能再进 `Press(..., isAdding:false)`。

🟡 **FakePage 测不了「用户点 cookBtn 被拦截」和「插件自己的 click 要放行」，除非补事件模型**

证据：

1. `FakeElement.addEventListener` 只有 `(type, listener)`，忽略 capture（`FakePage.js:100-103`）。Document 才有 `isCapture`（`:273-278`）。所以拦截必须绑在 **cooking iframe 的 document** 上，和现有 `delegate` 一样；绑在 `#cookBtn` 上，测试里 capture 参数会被丢掉。
2. `cook.click` 被覆盖成只 `cookPresses++`（`FakePage.js:480-481`），**不 `dispatch`**。`pressStart` → `cook.click()` 这条现有测试（`PageScriptTests.cs:476-490`）永远进不了拦截器，也验不了 `lettingStart`。
3. 用户点击走 `click()` → `dispatch`（`FakePage.js:504-517,546-548`）。事件对象只有 `stopPropagation`，**没有 `preventDefault` / `stopImmediatePropagation`**。按设计那两行一写，`PageScript.Click(cookBtn)` 会在 Jint 里 TypeError。
4. `dispatch` 的 capture 阶段会跑完 document 上**所有** capture 监听，不支持 `stopImmediatePropagation`。同一 document 上现有 `__chPress` 监听和 cook 拦截会都执行；cookBtn 没有 `__chPress`，现有监听会 early return，实际还能共存。

**建议**：

- 生产：在 `delegate(doc)` 的 capture `click` 里，`e.target.closest('#cookBtn')`（或 id 判断），`n>1 && !station.lettingStart` 时 `stopPropagation` + `sendAction('chain|'+n)` 并把 N 立刻置 1。`pressStart` 里 `lettingStart=true` 再 `cook.click()` 再清掉（假页测不到也要写，真机 `element.click()` 会走捕获）。
- 测试：给 FakePage 事件补 `preventDefault` / `stopImmediatePropagation`（可做成 `stopPropagation` 的别名）；`cook.click` 改为 `cookPresses++` **并且** `dispatch(cook,'click')`。这样 N=1 用户点会加 `cookPresses`，N>1 第一次用户点不加、只发 `chain`，start token 那次因 `lettingStart` 才加。做不到就按设计降级：只测 `chainMax`、`chain|5` 解析、次数器 DOM；拦截标为手工冒烟，不要假装测过。

🟡 **`PressChain` 必须走 `Press()` 或至少 `Status`**  
队列开灶的 toast 走 `Toast`（`CookSession.cs:237`），不解 busy。连做是页面 `sendAction` 发起的，和 fill/queue 一样要 `Status`。失败（锅空/火锅/黑暗料理）也要 Status，否则 busy 卡死。

💭 次数器不要做成 `pageButton`（那会带 `__chPress`，现有 capture 会 `stopPropagation`）。用普通节点 + 自己的 click，或把 `__chPress` 设成改 N 的函数并允许在 cookBtn 拦截之前处理。

---

## 3. CookSession.Take：按 recipeId Remove → Consume

两处都会改队列，缺一不可：

```
QueueCook.Run   51: foreach (var cooked in turn.RecipeIds) queue = queue.Remove(turn.StoveId, cooked);
CookSession.Take 230: foreach (var recipeId in turn.RecipeIds) _queue = _queue.Remove(turn.StoveId, recipeId);
```

`Run` 里那份是**本 tick 多灶**用的工作副本：第一灶装完后 `game.Read()` 再给第二灶做 `Reservation.Of`。若不从本地 queue 拿掉已做的任务，第二灶仍会给第一灶「剩下的队列」留料，可能把第二灶的食材划走（现有测试 `Food_one_stove_used_is_not_planned_again_for_the_next`，`QueueCookTests.cs:141-152`）。`Take` 改的是会话里下一轮用的 `_queue`。

🔴 **`JobsConsumed` 只给「次数」不够：跳过队头再 Consume(0) 会删错任务**

设计第 7 节要求：钉死下一锅不够 → **不 Consume**，去做后面的任务；一锅多道菜谱则每个装入的菜谱任务 Consume 一次。

今天 `Remove(recipeId)` 是按 Id 找**被做的那道**，被跳过的队头还在。例如队头钉死不够、第二条菜谱 StirFry 做成了：`Remove(StirFry)` 只拿掉第二条。

若实现成：

```csharp
for (var i = 0; i < turn.JobsConsumed; i++)
    _queue = _queue.Consume(turn.StoveId, 0);
```

在「跳过队头」时，第一次 `Consume(0)` 减的是**没做成的钉死**，真正做成的菜谱还在后面。钉死 x4 被跳过时更糟：一次 `Consume(0)` 只把 Count 4→3，玩家会看到「食材不足」的钉死在慢慢变少，后面的菜却永远出不了队。

一锅多道中间有空洞时同样坏。现有 `NextDishes` 对 `takes==null` 是 `continue`（`QueueCook.cs:74`），可以装下标 0 和 2、跳过 1。按 recipeId Remove 仍然对；按次数从 0 Consume 两次会删掉 0 和 1，留下 2。

**建议**（仍不改设计文档，实现时自行收紧契约）：

- `QueueTurn` 不要只带 `int JobsConsumed`。带 `IReadOnlyList<int> ConsumeAt`（任务下标，**从大到小** Consume，避免前移）。或带「本锅实际消耗的任务」稳定身份。
- `Run` 本地副本和 `Take` 的 `_queue` 用同一组下标。
- 禁止任何 `Remove(stove, recipeId)` 残留在开灶成功路径上（钉死 `RecipeIds` 为 `[40,41]` 时，先 Remove 40 再 Remove 41 会误删后面的 41 菜谱任务——这正是设计要禁的）。

`Press(..., isAdding:false)` 仍可按「第一个 `!IsPinned && RecipeIds[0]==id`」给菜谱排队按钮留着；队列页不要走它。

---

## 4. QueueCook.NextDishes / StartIds / 一锅多道

`NextDishes` 今天把 `queued[index]` **当成 recipeId int**（`QueueCook.cs:70-84`）：

```csharp
var takes = reservation.For(stove.FurnitureId, index);
... TryGetValue(queued[index], out var recipe) ...
if (used + slots > stove.MaxFood) continue;
if (!kitchen.IsMultiPot) break;
```

类型一改，这里直接编不过。行为上也不能「改个类型就完」。

🔴 **Turn 按「一道菜一份 takes」MoveIn，钉死一锅多道会把同一锅 Pin 搬两次**

`Turn`（`QueueCook.cs:115-137`）对 `NextDishes` 返回的每一对 `(recipe, takes)` 调一次 `CookRun.MoveIn`，最后 `StartIds(book, loaded)`。

钉死任务的 Pin 是**整锅合并**的 ItemId+数量，`RecipeIds` 可能是预览里的两道（设计第 11 节「一锅两道」）。若把 `PlanPinned` 的 takes 挂到每个 recipe 上再沿用现循环：

- `MoveIn` 同一批 InstanceId 两次，第二次库存已空，走「MovedSome」或第一道成功、第二道把锅弄脏；
- `JobsConsumed` 若按 recipe 数记成 2，一条钉死会被 Consume 两次（Count 4→2）。

`StartIds(Cookbook, IReadOnlyList<Recipe>)`（`QueueCook.cs:146-147`）本身可以复用：精确菜谱在前、tag 带同 Tags 各档（`:90-102`）。钉死开灶应：**MoveIn 一次 Pin takes → `StartIds(book, 该任务的 Recipe 列表)` → 该任务 Consume 一次**，然后**结束本轮装锅**。不要把队里下一条菜谱再 `dishes.Add`。

**建议把一轮装锅的结果做成显式结构**，例如：

- 菜谱拼接：`[(jobIndex, recipe, takes), ...]`，受 `MaxFood` / 下一份将是钉死则停；
- 钉死原子：`{ jobIndex, recipes: job.RecipeIds, takes: PlanPinned }`，不再追加。

`CanCook` 对钉死要检查 **每一个** `RecipeIds`（未解锁、灶不收、黑暗料理）。预览来的一般没问题，队列里过了几锅之后等级/灶类型变了要能跳过。

现有一锅多道黄金值（`QueueCookTests.cs:214-299`）在「全是 Count=1 菜谱任务、中间无钉死」时应保持：`RecipeIds` 仍是 `[PorkRice, PorkRice, PorkRice]` / `[PorkRice, StirFry]`，`Started.RecipeIds` 仍带 tag 各档。不要为了钉死把菜谱拼接也改成「一次只做一条任务」。

🟡 **`used + slots > MaxFood` 的 `continue` 对钉死应变成「整任务跳过」**  
现在装不下就试后面更小的菜（`QueueCookTests.cs:230-239`）。钉死是原子锅，装不下应跳过该任务剩余 Count，不能拆一半、也不能用后面菜谱把锅填满。

---

## 5. Reservation.For(index)：展开锅序 vs 队列页任务行

这是最容易「编译过、行为错」的点。设计第 7 节自己写了两套规则，但没给方法名。

今天（`Reservation.cs:38-45,54-55`）：

- `Of`：对每个 **recipeId** 调一次 `Plan`，`stoveTakes` 与队列等长；
- `For(stove, index)`：那个位置的 takes。

`WriteQueueCovered`（`CookView.cs:222`）和 `NextDishes`（`QueueCook.cs:72`）都把这个 index 当成队列下标。

设计要：

1. `Of` 按任务、钉死 `Count` 次 `PlanPinned`，takes 列表长度 = Occupied（锅序）；
2. 队列页一行一个任务，`queueCovered[i]` = **该任务下一锅** 的 PlanPinned 非 null。

若实现只改了 (1)、忘了 (2)：队头钉死 Count=4，后面一条菜谱。

- `queueCovered[0]` 碰巧还对（锅序 0 = 钉死下一锅）；
- `queueCovered[1]` 读的是锅序 1 = 钉死的第 2 锅，不是那条菜谱。食材够 4 份钉死、不够后面的菜时，第二行会显示「等待中」。

反过来，若 `For` 仍按任务下标、但 `Of` 把 Count=4 合成一次 takes：留料会少扣 3 份，和「Count=3 扣 3 份」（设计测试计划）矛盾。

🔴 **必须提供两个查询，禁止 `For(stove, jobIndex)` 一身兼两职**

建议 API（名字不重要，边界要硬）：

```csharp
// 锅序：给需要「展开后第 n 锅」的调用（若还需要）
IReadOnlyList<Take>? ForPot(long stoveId, int potIndex);

// 任务行：给 overlay / NextDishes
IReadOnlyList<Take>? NextPot(long stoveId, int jobIndex);          // 该任务尚未做的第一锅
IReadOnlyList<IReadOnlyList<Take>?> Pots(long stoveId, int jobIndex); // 长度 = 剩余 Count
```

`WriteQueueCovered` 只调 `NextPot`。`NextDishes` 遍历 **任务** 而不是 `0..Occupied`：钉死用 `NextPot`，失败则跳过整个任务（本轮不 Consume）；菜谱任务用 `NextPot`，能放下就继续，下一份将是钉死则停。

`Reservation.Of` 内部可以仍按 Count 展开扣库存（设计：「第 3 份不够时前 2 份仍占料」），但不要把展开后的下标泄漏给页面。

`CookRun.PlanPinned` 放在 `CookRun` 即可：`Cover` / `Ordered` 已是同类私有方法（`CookRun.cs:247-276`），按 `stack.ItemId == need.ItemId` 过滤，不走 `Finder.Matching` 的类型匹配。无需改可见性。

---

## 6. 现有测试黄金值哪些会碎

分三档：**编不过**、**断言值要改**、**行为应保持（改完还得是这个值）**。

### 编不过（签名）

- `CookQueueTests.cs:30`：`Assert.Equal(new[] { PorkRice, StirFry }, queue.For(Stove))` —— `For` 不再是 `int[]`。改成比 `RecipeIds[0]` 或 `QueueJob.Recipe(...)`。
- `CookQueueTests.cs:52-53`：`after.For(Stove).Count` / `DoesNotContain(StirFry, ...)` —— Count 在钉死后是任务数不是占格；全菜谱队列时 Count 仍可当条数。
- `CookQueueTests.cs:68`：`Remove(Stove, PorkRice)` 仍应存在（Press 取消），但成功路径不要用。
- 所有 `new StationExtras(..., Array.Empty<int>() | int[])`：`PageScriptTests`、`CookSpeedupTests.cs:26`、`CookWarmUp.cs:66,71`。
- `PageScriptTests.cs:588-599`：`fillQueue` 把 `overlay.queue[i]` 当 number（`page.js:950-962`）。对象化后 `recipeOf(id)` 会坏；`unqueue|`+id 要改成下标。
- `ParseTests.cs:17`：`Unqueue(12)` 仍合法（12 既是 id 也曾是下标）。必须加 `unqueue|0` 成功、`unqueue|-1` / 缺参数为 null。`Anything_else` 里没有 `unqueue|0`，不会误伤；**不要把 `unqueue|0` 放进 InlineData 非法集**。

### 断言值要改（协议 / 文案 / 形状）

- `The_Queued_tab_lists_the_queue_in_order_and_Remove_takes_one_off`（`PageScriptTests.cs:588-599`）：现在点 Pork Rice 发 `Unqueue(PorkRice)`。`PorkRice==1`（`FakeGame.cs:24`），队列是 `[StirFry, PorkRice]`，改下标后点第二行仍是 `unqueue|1`，**这条会碰巧绿**。点第一行才会从 `unqueue|2` 变成 `unqueue|0`。补一条队头移除，避免假绿。
- `The_cooking_screen_has_a_Queued_tab_counting_the_stove_queue`（`:509-515`）：badge「2」在对象数组下仍是 length=2；钉死 x4 若仍显示 1，要有专门用例。
- `A_queued_dish_no_food_is_set_aside_for_shows_as_short`（`:731-740`）：`waiting,short of food` 依赖 `queueCovered` 与行对齐。下标错了这条会红或假绿。
- overlay JSON 快照：`OverlayDeltaTests` 比整串（除 book 压缩外）。`queue` 从 `[1,2]` 变成对象数组，第一次发送的 JSON 全变；算法不用改，**不要写死旧 queue 数组的字符串**。
- `TextsTests.Every_word_page_js_looks_up_exists`（`TextsTests.cs:59-70`）：`say('chainTimes')` / `say('queuePinned')` 必须进 `Texts.Page`。
- `TextsTests.Every_text_has_plain_english_and_a_chinese_translation`（`:26-36`）：En 必须是 ASCII（`ch is >= ' ' and <= '~'`），且 En 有字母时 Zh 必须有汉字。设计第 8 节 `queuePinned` 中英都是「同样食材」、`chainTimes` 中英都是 `x{0}`，**照抄会红**。En 用 `Same ingredients` / `x{0}`，Zh 用 `同样食材` / 带汉字的次数格式（例如 `{0} 锅`）。

### 行为应保持（黄金值不要改）

这些是排队/留料/开灶的回归锚，改编签名后数值应照旧：

| 测试 | 黄金值 | 为什么还要成立 |
| --- | --- | --- |
| `QueueCookTests` 开灶 / tag 各档 / 缺料跳过 / 无燃料 | `RecipeIds`、`Started.RecipeIds==[StirFry,FancyStirFry]`、Waiting 文案 | 全是菜谱任务时与现在同一条路径 |
| `At_the_multi_pot_level_one_pot_cooks_every_queued_dish_that_fits` | `[PorkRice,PorkRice,PorkRice]` | 三个 Count=1 菜谱任务，不是一条 Count=3 |
| `An_exact_dish_is_started_before_a_food_type_dish_queued_ahead_of_it` | Start 顺序 `[PorkRice, StirFry, FancyStirFry]` | `StartIds` 精确优先，钉死也应复用 |
| `ReservationTests` 按份/整堆/先到先得 | `For(Kitchen,0)` instance ids、`For(Kitchen,1)==null` | 菜谱任务 Count=1 时锅序=行序 |
| `CookQueueTests` 满 20 拒绝、跨灶留料、Remove 只去掉第一个 StirFry | 文案 `The queue is full.` / `Removed Stir Fry...` | Press 取消仍按第一个匹配菜谱任务 |
| `CookRunTests` Load/Repeat 不碰已留料 | 另一灶 queued PorkRice 时 Fill 失败 | `Reservation.Of` 仍先走完全部灶 |
| `PageScriptTests` start token 按一次 cookBtn | `cookPresses==1`，烹饪中为 0 | N=1 不拦截时 `pressStart` 不变 |
| `OverlayPrintTests.Queuing_a_dish_on_any_stove_changes_the_print` | 排队/换序 print 不等 | 改完指纹算法后「不等」关系还要在 |

新测试（设计第 12 节）应另开，不要改写上面这些的期望来「迁就」钉死。

---

## 7. 其它建议与 nits

🟡 **`chainMax` 计算不要把锅内物算进 ExtraCopies**  
`ReadStock` 跳过灶（`GameCooking.cs:385-405,528-540`）。`ExtraCopies` 用 `kitchen.Stock` 即可，不要再减 `stove.Pot`（会减两次）。FakeGame 的 Stock 与 Pot 本来就是分开的，单测会碰巧正确；不要在 PlanPinned 里再排除 OwnerId==Workbench，以免和「锅外库存」定义漂。

🟡 **`Prepend` 合并条件要写成显式相等**  
record 默认相等依赖 `Pin` 列表顺序。工厂必须按 ItemId 升序合并。否则同一锅两次连做因 Pin 顺序不同而插两条。

🟡 **关界面 / 换灶要丢掉 N**  
`station.started` 已经跨 overlay 存活。次数若也放 `station` 上，关灶再开会带着上次的 5。在 `!overlay.show` 或 `stove` 身份变化、Pin 签名变化时置 1。

💭 `QueueTurn` 的 `Wait(...)` 现在 `RecipeIds: Array.Empty<int>()`（`QueueCook.cs:162`）。加字段时给 `ConsumeAt` 默认空列表，避免所有 Waiting 测试改构造。

💭 设计第 8 节 `ChainCapped` 没有完整中英句。实现前写进 `Texts`，并过 `TextsCheckTests`（中英占位符数量一致）。

---

## 实现时建议的落地顺序（与设计第 15 节兼容，多两道闸）

1. `QueueJob` + `CookQueue`（`Occupied`/`Prepend`/`RemoveAt`/`Consume`）+ 改编 `CookQueueTests`。**先写 `Consume(stove, jobIndex)` 和「跳过队头再删第二条」的测试。**
2. `Reservation` 两个查询 API + `PlanPinned` + `ReservationTests`（含钉死 Count=3 扣 3 份，以及 `queueCovered` 用任务下标的用例）。
3. `QueueCook` 原子钉死 / 菜谱碰到钉死停止拼接；`QueueTurn.ConsumeAt`；`Run` 与 `Take` 用同一组下标。回归现有多灶、一锅多道黄金值。
4. Overlay 对象数组、`PageCommand` 的 `TryIndex`、`queueFull=Occupied`、次数器 UI（先不拦截）。
5. `PressChain` + document 捕获拦截 + FakePage 事件补齐（或明确降级不测拦截）。

---

## 证据清单

- 已读设计：`docs/superpowers/specs/2026-12-21-pot-chain-cook-design.md`
- 已读关键代码：`CookQueue.cs`、`QueueCook.cs`、`Reservation.cs`、`CookView.cs`、`OverlayPrint.cs`、`PageCommand.cs`、`CookRun.cs`、`StartWant.cs`、`CookSession.cs`、`CookPage.cs`、`GameCooking.cs`（Stock/灶排除）、`GameCooking.Queue.cs`（IdleStoves 跳过火锅）、`page.js`、`FakePage.js`、`Texts.cs`、`TextsTests.cs`
- 已读测试：`CookQueueTests.cs`、`QueueCookTests.cs`、`ReservationTests.cs`、`PageScriptTests.cs`、`ParseTests.cs`、`OverlayPrintTests.cs`、`CookRunTests.cs`、`CookWarmUp.cs`
- 未跑 `dotnet test`（本任务只评审、不实现）
- 未改设计文档、未改产品代码

---

## 下一步

先补 blocker 对应的类型/API 再写功能：`TryIndex`、`Reservation.NextPot`、`QueueTurn.ConsumeAt`、钉死一轮只 `MoveIn` 一次。这四项不定，page.js 次数器可以后做，队列行为做不对。
