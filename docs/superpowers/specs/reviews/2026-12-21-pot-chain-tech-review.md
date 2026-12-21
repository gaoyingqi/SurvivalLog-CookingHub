# 技术评审：钉死当前锅并连做 N 次

**评审对象**：`docs/superpowers/specs/2026-12-21-pot-chain-cook-design.md`  
**日期**：2026-12-21  
**对照代码**：工作区 `/Volumes/work/third/SurvivalLog-CookingHub` 当前树（未改设计、未写实现）  
**结论**：**needs revision** — 方向成立，不能按文档原样开工。先修 critical 下标/协议/Consume 语义，再实现。

---

## 总评

中方案（队列升级为 `QueueJob`，连做走队头钉死任务）与现有「一套留料、一套队列页、一套 20 格、IdleStoves 填锅」结构匹配，N>1 拦截 `#cookBtn` 也确实是开灶时序的正解。

但不能直接实现。文档把三种下标混成一种、用 `JobsConsumed` 次数代替「删哪几条」、`unqueue|0` 会被现有 `TryId` 丢掉。这三处任一按字面做，队列页或自动开灶会删错行。

| 维度 | 判断 |
| --- | --- |
| Completeness | 主路径块齐全；缺 Consume 的目标列表、Reservation↔队列行对照表、`unqueue` 解析允许 0、`queueFull`/Occupied、`QueueCook.Run` 本地队列、busy 与拦截交互 |
| Correctness | 对现队列=`IReadOnlyList<int>`、`Remove(recipeId)`、`Reservation.For` 与队列同下标、IdleStoves 空锅、Stock 不含锅，描述正确。对「JobsConsumed 次数」「TryId 复用」「chainMax 按件数」与代码不符或会做错 |
| Feasibility | 单 PR 改签名+页面协议可行；无 Stacking 时「同一数量」只能走现有整堆 `MoveUnits`，必须写进契约，不能暗示能精确复现锅内件数 |
| 竞态 | N>1 拦截避免「游戏先清锅」是对的；未处理 `isBusy` 吞点击、N 重置与 `pressStart` 先后、关界面丢 token |
| 无歧义 | 第 7 节 Reservation 两段实现建议冲突；`queue` 是否内嵌 pin 留了两个形状；工程师无法唯一实现 Consume |

**N=1**：开灶路径可以做到不拦截、不入队，这一点成立。但次数器出现、`queue` JSON 变对象、`unqueue` 改下标，界面和协议都不是「与现在完全一样」。

---

## 现有系统（代码事实，用来打文档）

- 队列是每灶 `IReadOnlyList<int>` 菜谱 ID，满员看 `For(stoveId).Count`，删除按**第一个匹配 recipeId**（`src/CookingHub/Core/CookQueue.cs:10,16-31`）。
- `Reservation.Of` 按 `queue.For` 的同一下标逐道 `Plan`；`For(stoveId, index)` 的 index 就是队列行下标（`Reservation.cs:38-55`）。
- `QueueCook.NextDishes` 同样用该 index；不够就 `continue` 做后面的。`Run` 用 `turn.RecipeIds` 对**本地** `queue.Remove(stove, recipeId)`；`CookSession.Take` 再对会话 `_queue` 做一次同样的 `Remove`（`QueueCook.cs:50-51,70-84`；`CookSession.cs:230`）。
- `StartWant.QueuedPot`：空闲、锅非空、预览有非 0 且全非黑暗料理；**不检查 `IsKnown`**（`StartWant.cs:29-38`）。
- `IdleStoves`：未在煮、无成品、非火锅、锅里没有任何物品（`GameCooking.Queue.cs:147-149`；`Model.cs:194-195`）。
- `Kitchen.Stock` 不含锅内、不含锁定（`GameCooking.cs:385-399`）。
- 无 Stacking 时 `MoveUnits` 整堆 `QuickMove`；`Reservation.Without` 在 `isByUnit==false` 时扣 `take.Count`（整堆）而非 `take.Units`（`GameCooking.cs:138-171`；`Reservation.cs:63-70`；`ReservationTests.cs:38-45`）。
- `page.js`：`sendAction` 有 `isBusy`（`page.js:67-76`）；烹饪 iframe 已有**捕获阶段** click 委托（`page.js:385-397`）；`pressStart` 凭 start token 调 `cook.click()`（`page.js:1228-1237`）；队列页 `unqueue|` + **recipeId**（`page.js:950-962`）。
- `PageCommand.TryId` 要求 `id > 0`（`PageCommand.cs:66,75`）。`unqueue|0` 今天不是合法消息，改成 0-based 下标后第一行会解析失败。
- Overlay：`queue` 是纯 ID 数组；`queueFull` 用 `station.Queue.Count`；`queueCovered[i]` 用 `Reserved.For(stove, i)`（`CookView.cs:64-66,217-224`）。

---

## Issues

### Issue 1: `unqueue|0` 会被现有 `TryId` 丢掉，队列第一行无法移除

- **Severity**: critical
- **Section**: 9. 页面协议；5. `RemoveAt`；12. 测试计划 PageCommand
- **Description**: 文档规定 `unqueue|{index}` 为 0-based 任务下标，并说解析失败返回 null 与现在一致。现在 `unqueue` 走 `TryId`，而 `TryId` 是 `int.TryParse(...) && id > 0`（`PageCommand.cs:66,75`）。测试也把 `fill|0` / `queue|0` 当作非法（`ParseTests.cs:24-28`）。若实现时复用 `TryId`，`unqueue|0` 恒为 null，队列页第一行的「移除」无效果。文档只写了 `chain` 的 n 必须 `>= 2`，没有写 unqueue 必须允许 0、禁止复用 `TryId`。
- **Suggestion**: 新增 `TryIndex`：`>= 0` 的整数（可再设上限，例如 `Limit-1`）。`PageCommand.Unqueue` 字段不要再叫 `RecipeId`。测试显式覆盖 `unqueue|0` 成功、`unqueue|-1` / 缺参数为 null。`CookSession` 出界 index 不改队列、给 toast。
- **Status**: open

### Issue 2: `JobsConsumed` 只是次数，队头被跳过时会删错任务

- **Severity**: critical
- **Section**: 7. QueueCook.NextDishes / Take；5. `Consume`；12. QueueCook 测试
- **Description**: 现实现按**实际装入的 recipeId** 删除，因此「第一道不够、做第二道」是对的：队列 `[PorkRice(缺料), StirFry]` 会 `Remove(StirFry)`，留下缺料的那道（`QueueCook.cs:70-84`；`QueueCookTests.cs:46-56`；`CookSession.cs:230`）。文档既要保留「下一锅不够则跳过、做后面的」，又说 Take 改为按 `JobsConsumed` **次数** 调 `Consume`。若写成 `for _ in JobsConsumed: Consume(stove, 0)`，上面例子会先 Consume 队头缺料任务，装进锅的那道反而留在队列里。钉死任务跳过剩余 Count 再做后面的菜谱任务，是同一类错误。`Consume(index)` 还有下标漂移：先 Consume 0 再 Consume 1，第二条已经不是原来的 1。
- **Suggestion**: `QueueTurn` 带 **被消耗任务的下标列表**（或稳定 job 身份），按**降序** `RemoveAt`/`Consume`，禁止只传次数。`QueueCook.Run` 里对后续灶的本地 `queue` 必须用同一列表（见 Issue 7）。回归测试必须包括：队头钉死下一锅不够 → 做后面的菜谱任务 → 队头钉死仍在、被做的菜谱任务消失。
- **Status**: open

### Issue 3: Reservation 锅序下标、队列行下标、`unqueue` 下标三套未对齐

- **Severity**: critical
- **Section**: 5. 数据模型；7. Reservation / queueCovered；8. 队列页
- **Description**: 今天三处共用一个 index：队列条目 = Reservation 槽 = overlay `queueCovered` =（若改协议）unqueue 目标（`Reservation.cs:38-55`；`CookView.cs:217-224`；`QueueCook.cs:70-72`）。文档把队列改成「一行一个 `QueueJob`，钉死 x4 占一行但 `Slots=4`」，同时又建议 Reservation「按 Count 展开成 Occupied 个一锅，`Reserved.For(stove, index)` 仍是锅序」。结果：

  | 调用方 | 文档暗示的 index | 长度 |
  | --- | --- | --- |
  | `overlay.queue` / `unqueue` / `RemoveAt` | 任务序 | 任务数（x4 算 1） |
  | `Reservation.For`（若展开） | 锅序 | Occupied（x4 算 4） |
  | `queueCovered[i]` | 写「与 queue 等长，按任务走」，又写看「下一锅」的 PlanPinned | 未定义如何从锅序映射 |

  `WriteQueueCovered` 现在是 `for i in 0..Queue.Count: Reserved.For(stove, i)`（`CookView.cs:222`）。类型改成 `IReadOnlyList<QueueJob>` 后若 Reservation 已展开，`i` 会错位：任务 0（Count=4）的 covered 只看了锅 0，任务 1 会去读锅 1（仍是钉死的第 2 锅），而不是下一个菜谱任务。第 7 节前半还写「中间某次失败则 null，再往后仍试」，后半选定「下一锅不够则跳过整个剩余 Count」——实现者会做出两种 Reservation。
- **Suggestion**: 写死一张对照表，例如：Reservation **按任务存** `IReadOnlyList<IReadOnlyList<Take>?>`（内层长度 = Count，一次失败则该任务剩余全 null，与跳过规则一致）；`ForJob(stove, taskIndex)` 给队列页；`NextPot(stove, taskIndex)` 给 `queueCovered` 与 `NextDishes`。禁止 `For(stove, int)` 同时服务两种序。删掉「再往后仍试」那段备选。
- **Status**: open

### Issue 4: ExtraCopies / chainMax 按件数，实际留料与入锅按整堆

- **Severity**: major
- **Section**: 6. ExtraCopies / chainMax；7. PlanPinned；11. Stacking / Cover
- **Description**: 目标写「放入同一批 ItemId+**数量**」。`ExtraCopies` 是 `floor(锅外新鲜件数 / PinNeed.Count)`。默认无 Stacking 时：`Plan`/`Cover` 的 `Take.Count` 是整堆大小，`Reservation.Without` 扣整堆（`ReservationTests.cs:38-45`），`MoveUnits` 走 `QuickMove` 整堆进锅（`GameCooking.cs:138-171`）。例：Pin 要 5 肉，库存一堆 10 → ExtraCopies 至少 2；第一次 PlanPinned 把 10 整堆留走并可能整堆入锅，第二份立刻不够。`chainMax` 会允许玩家选到做不到的 N。有 Stacking（`SlotsByUnit`）时按份扣，件数公式才接近。文档「走现有 MoveUnits / Cover」等于接受整堆语义，与「同一数量」字面冲突。
- **Suggestion**: 契约改为：ItemId 钉死保证成立；数量遵循**现有填锅语义**（无 Stacking = 整堆，有 Stacking / IsByUse = 按份）。`chainMax` / `remaining` 必须用与 Reservation 相同的模拟（连续 `PlanPinned` + `Without`），禁止裸 `floor(件数/需求)`。测试覆盖「一堆 10、Pin=5 → ExtraCopies=1 不是 2」。
- **Status**: open

### Issue 5: N>1 拦截先 `preventDefault` 再 `sendAction`，busy 时点击被吃掉且不开灶

- **Severity**: major
- **Section**: 6. 开灶时序步骤 2–3；`page.js` sendAction
- **Description**: `sendAction` 在 `isBusy` 时直接 return，不发消息（`page.js:69-76`）。文档顺序是：拦截 → `preventDefault` + `stopImmediatePropagation` → `sendAction('chain|'+n)`。若此时 busy（刚点过排队/放入，或 5s 定时器未清），游戏开灶被拦住，chain 也没发出去。N=1 不拦截，不存在这问题。`CookPage.Status` 才会 `clearBusy`（`page.js:141-143`；`CookPage.cs:44-47`）；队列自动煮只用 `Toast`，不经过 `status()`（`CookSession.cs:252-253`）。PressChain 若只 Toast 不 Status，busy 会卡到超时。
- **Suggestion**: 拦截里若 `isBusy`：**不要** preventDefault（放行游戏按钮）或先不拦截。PressChain 必须走现有 `Press()`（`CookSession.cs:471-491`），失败也 `Status`。写测试：busy 时点 cookBtn，N>1 不得吞成「什么都不做」。
- **Status**: open

### Issue 6: 次数器复位与 `pressStart` / `lettingStart` 的先后未写死

- **Severity**: major
- **Section**: 6. 步骤 6–7；8. 次数器；14. 风险表
- **Description**: 文档同时要：拦截后发 chain、overlay 带 start token、`pressStart` 里 `lettingStart=true` 再 `cook.click()`、把 N 重设为 1。未规定 N 何时复位。若 overlay 到达时仍 N>1 且忘记 `lettingStart`，插件自己的 `cook.click()` 会被同一捕获监听拦下，再发一次 `chain|n`（`page.js:1228-1237`，拟新增监听）。若在 send 当时立刻把 N 置 1，则后续 `cook.click()` 走 N=1 放行，`lettingStart` 可以不要。双重点击在 busy 清掉、N 仍 >1 时会二次 `Prepend`；队头相同 Pin 会合并 Count，表现为「点一次连做变成更多锅」。
- **Suggestion**: 选定一条：**(A)** 拦截成功发送后立刻 N=1，插件 click 不再依赖 `lettingStart`；**(B)** 保留 N 直到 Status，但 `pressStart` 必须 `try/finally` 包 `lettingStart`，且发送中忽略用户二次 click。推荐 A，状态更少。
- **Status**: open

### Issue 7: 只改了 `CookSession.Take`，`QueueCook.Run` 仍按 recipeId 改本地队列

- **Severity**: major
- **Section**: 7. 末段 Take；13. 改动文件 QueueCook.cs
- **Description**: 同一 tick 多灶时，`Run` 用已经 `Remove` 过的本地 `queue` 给下一灶做 Reservation，避免两灶抢同一堆食材（`QueueCook.cs:46-51`；`QueueCookTests.cs:141-151`）。文档只写改 `CookSession.Take`。若 `Run` 仍 `foreach recipeId in turn.RecipeIds: queue.Remove(...)`：钉死锅 `RecipeIds=[40,41]` 会按菜谱 ID 删，可能删到后面同 ID 的菜谱任务，或一行钉死删两次；下一灶的留料也会错。
- **Suggestion**: `Run` 与 `Take` 共用「消耗哪些任务」的同一函数。测试：灶 A 钉死两道菜谱 ID，灶 B 排队其中一道，A 开灶后 B 的那道仍在。
- **Status**: open

### Issue 8: `queueFull` 仍用任务条数，钉死 Count>1 会绕过 20 格上限的 UI 门闩

- **Severity**: major
- **Section**: 5. Occupied；8. overlay；10. Overlay 增量（未列 queueFull）
- **Description**: 文档正确地把占格改成 `Count` 之和，`IsFull` 为 `Occupied >= 20`。Overlay 今天是 `station.Queue.Count >= CookQueue.Limit`（`CookView.cs:66`），菜谱行用 `overlay.queueFull` 藏「排队」按钮（`page.js:753`）。钉死 x4 是 1 个任务、4 格：Occupied=19 时 `Queue.Count` 可能仍 <20，按钮还在，`Add` 会因 IsFull 失败，体验是按钮可点却 toast 已满。反向：20 条 Count=1 时两者碰巧一致，测试容易漏。
- **Suggestion**: `queueFull` 改为 `Occupied >= Limit`。`tabCounts.queue` 若仍用 `queue.length` 则是「行数」不是格数，在第 8 节写明。
- **Status**: open

### Issue 9: ExtraCopies 忽略其他灶已留的料，连做会抢别人的 Reservation

- **Severity**: major
- **Section**: 4. 决策 5；6. ExtraCopies；11. 「已有菜谱队列」
- **Description**: 决策 5 只说不算**本灶**原队列留料（连做要插队抢走）。`Reservation.Of` 按灶 id 升序给**所有灶**留料（`Reservation.cs:34-48`）。`ExtraCopies` 若只看 `Kitchen.Stock` 新鲜件数（锅外、不含锁，`GameCooking.cs:385-399`），会把灶 B 已留的鸡也算进灶 A 的 chainMax。Prepend 后下一 tick，A 的钉死先扣，B 的队列变「食材不足」。现有 `Press` 加菜会走 `Covers`，不会这样超卖（`CookQueue.cs:43`）。
- **Suggestion**: 写清策略：**(1)** 连做允许抢**本灶**已留、但 `ExtraCopies` 扣除**其他灶**已留；或 **(2)** 故意全局可抢，并在 toast/队列说明里写。推荐 1。测试：B 已留最后一份钉死食材时，A 的 chainMax 不得把那份算进去。
- **Status**: open

### Issue 10: `#cookBtn` 拦截假设可被 document 捕获阶段的 `click` 挡住，且 target 就是按钮本身

- **Severity**: major
- **Section**: 6. N>1 步骤 1–3；14. 捕获阶段风险
- **Description**: 现 `pressStart` 能靠 `cook.click()` 开灶（`page.js:1228-1237`；`PageScriptTests.cs:476-486`），只能证明**合成 click** 对游戏有效，不能证明用户指针事件只有 click、没有先 `mousedown`/`pointerup` 就开灶。若游戏在 mousedown 已经 `RA_StartCook` 并清空工作台，拦 click 太晚，Issue 6 的 token 路径读到空锅，正好是文档要避免的竞态。另外：点击落在 `#cookBtn` 的子节点时，`e.target.id !== 'cookBtn'`；按钮 `disabled` 时文档未说是否仍发 chain。烹饪 iframe **已经**有捕获 click 委托（`page.js:385-397`），再加一个监听要规定顺序，或并进同一 handler。
- **Suggestion**: 实现前用游戏 UI 确认开灶事件。监听用 `closest('#cookBtn')`；`disabled` 不拦截不发 chain。与现有 `delegate` 合并。FakePage 的 `dispatch` 没有 `preventDefault` / `stopImmediatePropagation`（`FakePage.js:501-517`），要测拦截必须先补事件模型，不能只测 overlay 字段就算「N>1 不增加 cookPresses」。
- **Status**: open

### Issue 11: 钉死整锅的槽位数可能大于原锅，MaxFood 导致任务被永久跳过

- **Severity**: major
- **Section**: 7. PlanPinned / NextDishes；11. 一锅多道
- **Description**: 原锅能放下，不代表 `Cover` 再规划还能放下。无 Stacking 时整堆进锅，槽位按**堆数**计（`Stove.Room` 按 `Pot.Count` 堆，`Model.cs:135-136`；`CookRun.Slots`，`CookRun.cs:131-132`）。原锅 2 堆、库存 3 个小堆同一 ItemId 时，PlanPinned 可能要 3 槽。`NextDishes` 对 `used+slots > MaxFood` 是 `continue`（跳过该道，`QueueCook.cs:76-78`）。钉死若永远超槽，会一直跳过去做后面的菜，钉死行一直挂着。文档未要求检查 `Slots <= MaxFood`，也未说超槽时 toast。
- **Suggestion**: `PlanPinned` 失败或 `Slots > MaxFood` 视为「下一锅不够」，走既定跳过；队列行标不足。能在 chainMax 阶段用当前灶 `SlotsByUnit` 预检更好。测试：MaxFood 卡住钉死、后面菜谱仍做。
- **Status**: open

### Issue 12: 文案放错层，且 `queuePinned` 没有英文

- **Severity**: major
- **Section**: 8. 文案；`Texts.cs` 结构
- **Description**: `Texts.Page` 是 page.js 的 `say()` 词表（`Texts.cs:62-127`）。C# toast（`Queued`/`Starting` 等）是 `Phrase` 字段。文档把 `Chained` / `ChainCapped` 写在「文案（`Texts.Page`）」下，实现者会塞进 Page，page.js 从不 `say('Chained')`，语言切换也走错通道。`queuePinned` 写成「同样食材」/「同样食材」，英文 UI 会显示中文。`chainTimes` 两边 `x{0}` 可以。未规定截断时用 `Chained`、`ChainCapped` 还是两条都上；`remaining=0` 另有「只做这一锅」。
- **Suggestion**: `chainTimes`、`queuePinned` 进 `Texts.Page`（英文例如 "same ingredients"）。`Chained`、`ChainCapped` 做成与 `Queued` 同类的 `Phrase`，由 `PressChain` 经 `Status` 发出。写明：未截断只用 Chained（参数 = remaining）；截断只用 ChainCapped（含实际锅数）；remaining=0 用满员那条。
- **Status**: open

### Issue 13: 「预览全是已知」与 `QueuedPot` / `LastCooked` 不一致

- **Severity**: minor
- **Section**: 6. PressChain 校验；`StartWant.QueuedPot`
- **Description**: PressChain 要求预览「已知」非黑暗料理。`QueuedPot.IsMetBy` 只滤 RecipeId≠0 且非 DarkFood，不过 `IsKnown`（`StartWant.cs:31-37`）。`LastCooked.PendingOf` 才看 `IsKnown`（`LastCooked.cs:31-37`）。未知预览时：PressChain 拒绝（点击已被拦，玩家要点第二次且 N 可能已复位），或 AskToStart 后 token 因 QueuedPot 仍为 true 而发出去。`RecipeIds` 若不在 `Book`，`NextDishes` 的 `TryGetValue` 会跳过整锅钉死（`QueueCook.cs:74`）。
- **Suggestion**: PressChain 与 `QueuedPot` 用同一谓词。未知预览：不显示次数器，N=1 让游戏自己煮。钉死入队的 RecipeIds 必须都能在 Book 里解析，否则失败不改队列。
- **Status**: open

### Issue 14: 第 7 节内部自相矛盾（Count 展开策略）

- **Severity**: minor
- **Section**: 7. Reservation 两段
- **Description**: 先写「某次不够则该次 null，**后续次数也不再扣**」，紧接着「更简单：Count 次独立 PlanPinned，中间失败再往后仍试，与连续 4 个相同 recipeId 一致」。后面选定规则又是「下一锅不够则跳过**整个剩余 Count**」。对「每锅 Pin 数量相同」的情况，第一次 null 时 leftover 不变，后面本来也会 null，行为碰巧一样；实现者仍可能做成展开锅序 index（Issue 3）或在第一次失败后继续给后面 copies 占料。文档声称第 18 节无开放问题。
- **Suggestion**: 只保留选定规则，删除「再往后仍试」备选。Reservation 对一个钉死任务：从下一锅起连续 PlanPinned，第一次 null 则该任务剩余全 null。
- **Status**: open

### Issue 15: overlay `queue` 条目是否内嵌 pin 留了两种形状

- **Severity**: minor
- **Section**: 8. 队列页 JSON
- **Description**: 示例只有 `ids` / `pinned` / `count`，食材说明又说「`queuePins: [[...],...]` **或** 把 pin 放进每个 queue 对象」。page.js 与 `PageScriptTests` / `FakePage.js` 必须同一形状。钉死行不能复用菜谱 `where/missing`（那是类型配料，会显示「任意肉」而不是锁定的鸡肉）。
- **Suggestion**: 选定内嵌：`{ ids, pinned, count, pin: [{id,n}, ...] }`。菜谱任务 `pin` 省略或 `[]`。不要平行数组 `queuePins`（与 `queueCovered` 再错位一套下标）。
- **Status**: open

### Issue 16: N=1「完全不变」说得过满

- **Severity**: minor
- **Section**: 1. 玩家确认 2；6. N=1；17. 验收 3
- **Description**: 开灶：N=1 不拦截、不 Prepend，这点与代码路径兼容。但 chainMax≥2 时按钮旁有次数器；`queue` 从 int[] 变成对象数组；所有队列移除改 index。验收 3 只写「无拦截，无新队列条目」，与第 1 节「行为与现在完全一样」不完全同一句。工程师可能去保持 `unqueue|recipeId` 的 N=1 兼容，那是错的（文档第 9 节已破坏协议）。
- **Suggestion**: 改成：「N=1 时**开灶**与现在相同（游戏按钮、无新队列条目）。次数器、队列 JSON、unqueue 协议仍变。」
- **Status**: open

### Issue 17: 关界面 / token 超时后，第 1 锅不会被 IdleStoves 接手

- **Severity**: minor
- **Section**: 6. 失败表；11. 关界面
- **Description**: N>1 把同步开灶改成 4s start token（`CookSession.cs:18,244-249,374,445-450`）。关界面会 `_startUntil = 0`（`CookSession.cs:386-394`）。`IdleStoves` 要求锅空（`GameCooking.Queue.cs:147-149`），当前锅有食材，队列里的 N-1 不会开始，第 1 锅也不会自动煮。N=1 时玩家点击当下就已经开灶，关界面无此问题。失败表只写「用户可再点开始烹饪」，没写关界面。
- **Suggestion**: 失败表加：关界面 / token 过期 → 锅仍在、队列已有 N-1，须再打开点开始烹饪（此时 N 应为 1）。不要试图让 IdleStoves 去煮非空锅。
- **Status**: open

### Issue 18: PressChain 与 `AskToStart(QueuedPot)` 的成功/失败出口不完整

- **Severity**: minor
- **Section**: 6. PressChain 步骤 4–5；`CookSession.Handle`
- **Description**: `Handle` 对未知命令 throw（`CookSession.cs:312-313`）。必须有 `PageCommand.Chain` 分支。`Repeat` 在 Fill 成功后才 `AskToStart`（`CookSession.cs:330-339`）。PressChain 的第 1 锅已经在锅里，不 Fill，只 AskToStart，合理。未写：无打开灶、已在煮、火锅、黑暗料理时是否仍 `Refresh`；`remaining` 被截成 0 仍 AskToStart（与失败表一致，OK）。`Prepend` 与 `AskToStart` 非原子：Prepend 成功后 AskToStart 前理论上可穿插，同线程 Update 里实际风险低，但应写「同一 `Handle`/`Press` 内完成，中途失败要不要回滚 Prepend」。建议不回滚（失败表：remaining=0 仍煮第 1 锅；校验失败则**先**校验再 Prepend）。
- **Suggestion**: 伪代码顺序：读厨房 → 校验失败则 Status 返回（不改队列）→ 算 remaining → remaining>0 才 Prepend → AskToStart → Status（解开 busy）→ Refresh。禁止先 Prepend 再校验。
- **Status**: open

### Issue 19: FakePage 不足以证明 N=1 不拦截 / N>1 拦得住

- **Severity**: minor
- **Section**: 12. PageScript；`FakePage.js` dispatch
- **Description**: `cook.click` 被换成计数器（`FakePage.js:480-481`）。`dispatch` 先跑全部 capture，再冒泡，无视 `stopImmediatePropagation`（`FakePage.js:504-516`）。文档已允许「难以模拟则只测 overlay 与 chain 命令」。那条退路**测不到**拦截，而拦截是 N>1 的正确性核心（Issue 5、6、10）。
- **Suggestion**: 给 FakePage 补 `preventDefault`、`stopImmediatePropagation`、capture 监听中止；给 `#cookBtn` 一个冒泡/目标监听当「游戏开灶」。没有这些，不得把「N=1 游戏按钮可被直接点」标成已测。
- **Status**: open

### Issue 20: `QueueJob` 约束与 `Prepend` 合并条件可实现，但缺边界

- **Severity**: nit
- **Section**: 5. 约束 / Prepend
- **Description**: `IsPinned => Pin is { Count: > 0 }` 用的是列表长度，与任务 `Count`（锅数）同名，易混。`Prepend`「Pin 与 RecipeIds 序列相等」：RecipeIds 来自 `Forecasts` 顺序（`CookView.cs:111-115` 同类过滤），同一锅两次预览顺序若变则不合并、插两条。`Occupied + job.Count` 超 Limit 时截断 Count；合并队头时应用 `min(old.Count + add, old.Count + Limit - Occupied)`，文档只写了非合并插入。`Add(recipeId)` 不合并相邻相同菜谱，与现在多条 ID 一致，OK。
- **Suggestion**: Pin 列表长度用 `Pin.Count` 时在注释里写「条目数不是锅数」。Prepend 合并的 Limit 公式写进第 5 节。
- **Status**: open

### Issue 21: 钉死行名称 `Names(ids) + x{count}` 可能叠乘

- **Severity**: nit
- **Section**: 8. 队列页名称
- **Description**: `QueueCook.Names` 已把同一 ID 收成 `Pork Rice x3`（`QueueCook.cs:149-151`）。一锅两道相同菜（多锅位）再加任务 Count=4，会变成 `Pork Rice x2 x4`。少见，但规则应是：任务 Count>1 时在整锅描述后加「 x{count} 锅」，不要对已经 xN 的菜名再乘。
- **Suggestion**: 文案格式写死一种，例如 `Pork Rice, Stir Fry · 同样食材 x4`。
- **Status**: open

### Issue 22: 改动文件表漏了若干必改调用点

- **Severity**: nit
- **Section**: 13. 改动文件
- **Description**: 未列 `CookWarmUp.cs`（构造 `StationExtras` 时 `queue.For` 当 int 列表，`CookWarmUp.cs:66-71`）、`DishStore.Note` 仍可用 `For().Count > 0`（任务数即可）、`OverlayPrintTests` / `CookQueueTests` 大量 `IReadOnlyList<int>` 断言。`CookQueue.Remove(recipeId)` 若保留给 Press 取消排队，须写清与 `RemoveAt` 的分工；队列页不再走 Press。这些不挡设计，会挡「按表改完」。
- **Suggestion**: 补「所有 `StationExtras.Queue` / `CookQueue.For` 的测试与 `CookWarmUp`」。保留 `Remove(recipeId)` 仅作为 Press 取消的实现细节（内部转第一个匹配的非钉死 `RemoveAt`）。
- **Status**: open

---

## 专项核对（任务要求的 7 项）

### 开灶时序 vs 锅被清空

文档判断正确：`sendAction` 异步（`page.js:69-76`），游戏「开始烹饪」在同一次点击里就会开灶；只在 click 之后发 `chain|N`，C# 读锅会空。N>1 捕获拦截、快照、再 `AskToStart(QueuedPot)` + `pressStart` 的 `cook.click()` 与现网队列开灶一致（`CookSession.cs:232,244-249`；`StartWant.cs:29-38`）。第 1 锅有食材，`IdleStoves` 不要非空锅，QueueCook 不会在 token 窗口里把锅再填一次。

未闭合的竞态见 Issue 5、6、10、17：busy 吞点击、二次 chain、非 click 开灶、关界面丢 token。

### Reservation 下标 vs 队列行下标

**不一致**（Issue 3）。现代码一致；文档把任务行与「展开的锅序」拆开后没有映射函数。`queueCovered`「与 queue 等长」和 `Reserved.For(index)`「仍是锅序」不能同时按现 `WriteQueueCovered` 实现。

### QueueCook 原子钉死 vs 现有一锅多道

冲突是真实的，处理方向对：现 `NextDishes` 在 `IsMultiPot` 下会把后续够料且塞得下的菜都打进同一锅（`QueueCook.cs:80-83`；`QueueCookTests.cs:214-226,258-268`）。钉死必须停，否则会把队里下一道菜谱拼进「鸡肉+白菜」锅，破坏 Pin。Count=3 的钉死是 **3 次各一锅**，不是一锅煮三份（与「再做 N-1 **锅**」一致）。缺：超 MaxFood、JobsConsumed 在 skip 后的删除目标（Issue 2、11）。

### unqueue 协议破坏

有意识的破坏，范围也对（仅 page.js ↔ C#，无存档）。**实现陷阱**是 Issue 1：0 不是合法 `TryId`。`fillQueue` 今天发 `unqueue|`+recipeId（`page.js:962`），与 `ParseTests.cs:17` 一致，必须连同所有 PageScript 断言一起改。

### chainMax

公式 `1+min(ExtraCopies, Limit-Occupied)`、`<2` 不画次数器、锅内不算进 ExtraCopies，与 Stock 不含锅（`GameCooking.cs:385-388`）相符。错误在于 ExtraCopies 用件数而不是 PlanPinned 模拟（Issue 4），以及跨灶留料（Issue 9）。队列 18/20、N=5 → remaining=2 在「件数=格数」时成立。

### N=1 是否真不变

开灶：可以不变。产品表面与协议：变了（Issue 16）。拦截监听即使 N=1 也会挂上，只要 N===1 时绝不 `preventDefault` 即可；不要用 `TryId` 去解析 chain（chain|1 文档已规定为 null）。

### 文档内部矛盾

1. Reservation「不再扣 / 再往后仍试 / 跳过剩余 Count」三句（Issue 14）。  
2. 锅序 `For(index)` vs 任务序 `queueCovered` / `unqueue`（Issue 3）。  
3. 「同一批数量」vs「复用 Cover/MoveUnits 整堆」（Issue 4）。  
4. toast 词条写在 `Texts.Page`（Issue 12）。  
5. 「开放问题：无」但 queue 的 pin 形状未选（Issue 15）。  
6. N=1「完全一样」vs 协议/UI 必变（Issue 16）。

---

## Completeness 清单（缺块）

| 块 | 状态 |
| --- | --- |
| 问题/目标/非目标 | 有 |
| QueueJob / CookQueue API | 有；缺 Remove vs RemoveAt 分工、Prepend 合并时 Limit 公式 |
| 开灶时序 N=1/N>1 | 有；缺 busy、N 复位顺序、校验失败是否回滚 |
| PlanPinned | 有；缺 MaxFood、整堆语义 |
| Reservation | 有形状建议；缺唯一 index 语义 |
| QueueCook 原子/跳过 | 有；缺消耗**哪些**任务 |
| Overlay chainMax / queue 对象 | 有；`queueFull`、pin 形状未定 |
| PageCommand chain/unqueue | 有；缺 index=0 解析 |
| 文案 | 有；层级/英文错误 |
| 测试计划 | 覆盖面够；缺 skip+Consume、整堆 ExtraCopies、unqueue\|0、FakePage 事件 |
| 回滚 | 有（内存队列） |
| 实现顺序 / 单 PR | 合理，协议不要跨 PR |

---

## Feasibility

可行：改动面就是文档第 13 节那些 Core/Adapters/page.js/测试，外加 `CookWarmUp` 与全部 `StationExtras` 测试。不碰存档、不改游戏程序集，与现架构兼容。

工作量是 L3（多文件签名 + 页面协议），不是小修。单 PR 避免半残协议，同意。

不可行/需先改文档的：Issue 1–3。Issue 4 若不改文档，实现会「能跑」但 chainMax 骗人、后续锅件数与第一锅不同。

---

## 建议的实现前修订顺序

1. 修 Issue 1–3（协议 0、Consume 目标、三套下标）。  
2. 写死 ExtraCopies = 模拟 PlanPinned（Issue 4、9）。  
3. 写死拦截状态机：busy、N 复位、lettingStart（Issue 5、6）。  
4. 补 queueFull、Run 本地队列、文案层、pin JSON（Issue 7、8、12、15）。  
5. 用游戏确认 cookBtn 事件后再锁死第 6 节（Issue 10）。

修订完成前 **不要按该草案写代码**。

---

## 证据清单

**已读**

- `docs/superpowers/specs/2026-12-21-pot-chain-cook-design.md`（全文）
- `src/CookingHub/Core/CookQueue.cs`、`CookRun.cs`、`Reservation.cs`、`QueueCook.cs`、`StartWant.cs`、`PageCommand.cs`、`CookView.cs`、`OverlayPrint.cs`、`OverlayDelta.cs`、`Texts.cs`、`Model.cs`、`Finder.cs`、`LastCooked.cs`
- `src/CookingHub/Adapters/CookSession.cs`、`CookPage.cs`、`GameCooking.cs`（Stock / MoveUnits）、`GameCooking.Queue.cs`（IdleStoves / Start）
- `src/CookingHub/page.js`（sendAction、delegate、fillQueue、pressStart、station、STATION_CSS）
- `tests/CookingHub.Tests/ParseTests.cs`、`QueueCookTests.cs`、`ReservationTests.cs`、`CookQueueTests.cs`、`PageScriptTests.cs`、`FakePage.js`、`FakeGame.cs`（MoveUnits）

**关键定位**

- `PageCommand.cs:75` — `TryId` 拒绝 0  
- `QueueCook.cs:50-51,70-84` — 按 recipeId 删、null 则 continue  
- `CookSession.cs:230` — Take 再按 recipeId 删  
- `Reservation.cs:38-55,63-70` — 与队列同下标；无 by-unit 扣整堆  
- `CookView.cs:64-66,217-224` — queue 纯 ID、queueFull 用 Count、covered 同 index  
- `page.js:69-76,385-397,950-962,1228-1237` — busy、已有捕获委托、unqueue 用 id、pressStart  
- `GameCooking.cs:138-171,385-399` — 整堆移动；Stock 不含锅与锁  
- `GameCooking.Queue.cs:147-149` — IdleStoves 空锅非火锅  
- `StartWant.cs:29-38` — QueuedPot 不过 IsKnown  
- `FakePage.js:501-517` — 假事件不能测拦截  

**外部资料**：无。  
**未在游戏内验证**：`#cookBtn` 用户手势是否仅为 `click`（Issue 10）。
