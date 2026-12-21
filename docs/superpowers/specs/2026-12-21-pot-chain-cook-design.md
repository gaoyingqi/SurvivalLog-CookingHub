# 钉死当前锅并连做 N 次

**状态**：评审后修订（待你确认是否写实现计划）  
**日期**：2026-12-21  
**仓库**：SurvivalLog-CookingHub  
**范围**：中方案——队列条目升级为「菜谱任务或钉死锅任务」

评审记录：

- 技术：`docs/superpowers/specs/reviews/2026-12-21-pot-chain-tech-review.md`（needs revision；critical 3）
- 实现：`docs/superpowers/specs/reviews/2026-12-21-pot-chain-impl-review.md`（4 blocker）
- 产品：`docs/superpowers/specs/reviews/2026-12-21-pot-chain-product-review.md`（2 blocker）

本版已吸收全部 critical/blocker，以及会做错行为的 major。未在游戏里验证 `#cookBtn` 是否只靠 `click` 开灶，实现时先确认；若游戏在 `mousedown` 已开灶，拦截方案要改绑那个事件。

## 1. 问题

Cooking Hub 的排队只记菜谱 ID（`CookQueue`：`IReadOnlyDictionary<long, IReadOnlyList<int>>`，见 `src/CookingHub/Core/CookQueue.cs:10,22`）。

精确菜谱按指定 Item 配料；通用菜谱（tag recipe，`Recipe.IsExact == false`）按食材**类型**配，任意该类型可烹饪食物都可以（`CookRun.Plan`，`src/CookingHub/Core/CookRun.cs:219-223`）。玩家手动放进锅里的那批具体食材（例如鸡肉+白菜）无法在后续锅里锁住。

「重做上一道」同样只记菜谱 ID（`LastCooked`）。

玩家已确认：

1. 后面每锅用**锅里这批具体食材**（按 ItemId，不按类型替换）。
2. 次数选择放在游戏「开始烹饪」按钮旁边。
3. 第 1 锅用锅里现有食材马上做；后面 N-1 锅作为钉死任务**插到该灶现有队列前面**。

**N=1 的精确含义（修订）**：开灶路径与现在相同——不拦截 `#cookBtn`、不往队列加条目。次数器（当 chainMax≥2）、`overlay.queue` 改成对象数组、`unqueue` 改下标，这些仍然会变。

## 2. 目标 / 非目标

### 目标

- 锅里已有可开灶的预览（非黑暗料理、非火锅、未在烹饪，与 `StartWant.QueuedPot` 同一谓词）且按第 6 节模拟还够再做至少 1 锅同样食材时，开始烹饪旁出现次数器，范围 `1..chainMax`。
- 点开始烹饪：第 1 锅立即开灶；若 N>1 且能排，队头插入钉死任务，Count = N-1。
- 取走成品后，队列按现有节奏自动放入**同一批 ItemId**（数量遵循现有填锅语义，见 7.3）并开灶，灶界面关着也行。
- 通用菜谱不会在后续锅里换成其他同类型食材。
- 一锅多道时，整锅与当时预览的几道菜一起连做，不和下一条队列拼锅。
- 菜谱「排队」仍按菜谱配料（通用菜仍按类型）。
- 钉死任务食材不够时，**行留在队列里**、标「食材不足」、先做后面的（与现有排队公开说明相同）。不删剩余 Count，不 toast「已跳过」。

### 非目标

- 退出游戏后保留队列。
- 在「队列」页改次数、合并不同来源的任务。
- 「重做上一道」改为钉死食材。
- 火锅连做。
- 菜谱行「排队」上的次数器。
- 跨灶共享钉死任务。
- 次数器中间数字做成可输入（v1 只有 − / +）。

## 3. 术语

| 说法 | 含义 |
| --- | --- |
| 菜谱任务 | `Pin == null`。配料走 `CookRun.Plan`。 |
| 钉死锅 / 钉死任务 | `Pin != null`。配料按 Pin 的 ItemId，从库存拿同一种物品。 |
| 连做 | N>1：当前锅为第 1 锅，N-1 份钉死任务入队。 |
| 占格 | 任务占用 `Count` 格。每灶上限 `CookQueue.Limit`（20）。 |
| 任务下标 | `For(stove)` 里的行号。队列页、`unqueue`、`RemoveAt` 用这个。钉死 x4 仍是一行。 |
| 下一锅 | 某任务尚未做的第一锅。`queueCovered` 与 `NextDishes` 只看这个。 |
| 通用菜谱 | tag recipe，`Specific` 空、`Tags` 非空。 |

## 4. 关键决策

1. **队列升级为任务列表**，不另做「连做计数器」旁路。
2. **钉死任务带 `Count`，占格按 Count。** 移除一次减 1。
3. **N>1 拦截「开始烹饪」的 click（捕获阶段）**，快照锅后再走现有 start token。N=1 不拦截。
4. **钉死整锅原子**：不和下一条拼锅；一轮只 `MoveIn` 一次 Pin。
5. **连做插本灶队头**，抢走**本灶**原队列留料；**不抢其他灶**已留的料（`ExtraCopies` 扣除其他灶 Reservation）。
6. **`unqueue|{index}` 允许 0**，独立 `TryIndex`，禁止复用 `TryId`（`id > 0`）。
7. **消耗队列用任务下标列表 `ConsumeAt`**，禁止「按次数从 0 Consume」、禁止开灶成功路径再 `Remove(recipeId)`。
8. **Reservation 按任务存**，对外只提供任务下标查询，不把展开锅序泄漏给页面。
9. **拦截失败仍要能做第 1 锅**：能满足 `QueuedPot` 就 `AskToStart`；不能连做只 toast 原因。
10. **数量语义 = 现有填锅**：无 Stacking 整堆，有 Stacking / IsByUse 按份。`chainMax` 用连续 `PlanPinned`+`Without` 模拟，不用 `floor(件数/需求)`。

## 5. 数据模型

新建 `src/CookingHub/Core/QueueJob.cs`：

```csharp
public sealed record PinNeed(int ItemId, int Count);

public sealed record QueueJob(
    IReadOnlyList<int> RecipeIds,
    IReadOnlyList<PinNeed>? Pin = null,
    int Count = 1)
{
    public bool IsPinned => Pin is { Count: > 0 }; // Pin 条目数，不是锅数
    public int Slots => Count;                     // 占格 = 锅数
}
```

工厂：`QueueJob.Recipe(int recipeId)` → 菜谱任务 Count=1。`QueueJob.Pinned(recipeIds, pinNeeds, count)` 内把 Pin 按 ItemId 升序合并。

约束：

- `RecipeIds` 非空，每个 > 0，不含 `Recipe.DarkFood`，且都能在当前 `Cookbook` 解析。
- `Count >= 1`。
- Pin 若有：ItemId>0，每条 Count>0，按 ItemId 升序、同 Id 已合并。

`CookQueue`：

```csharp
public sealed record CookQueue(IReadOnlyDictionary<long, IReadOnlyList<QueueJob>> ByStove)
```

| 方法 | 行为 |
| --- | --- |
| `For(stoveId)` | 任务列表（任务下标空间） |
| `Occupied(stoveId)` | Σ `Count` |
| `IsFull(stoveId)` | `Occupied >= Limit` |
| `Add(stoveId, recipeId)` | 追加 `QueueJob.Recipe`；满则原样返回 |
| `Prepend(stoveId, job)` | 见下 |
| `RemoveAt(stoveId, index)` | 任务下标。Count>1 则 Count-1，否则删行 |
| `ConsumeAt(stoveId, IReadOnlyList<int> jobIndexes)` | 下标**从大到小**各 `RemoveAt` 一次（Count-1 或删行）。空列表不改队列 |
| `Press(...)` | 菜谱排队/取消。取消：第一个 `!IsPinned && RecipeIds[0]==recipeId` 再 `RemoveAt`。队列页不走这条 |

`Prepend`：

- 队头已是同一钉死（`Pin` 序列与 `RecipeIds` 序列相等）→ 新 Count = `min(old.Count + job.Count, old.Count + Limit - Occupied)`（Occupied 含 old）。加 0 则原样返回。
- 否则插入新任务，Count 截到 `Limit - Occupied`；截完为 0 则原样返回。

`OverlayPrint.AddQueue` 计入：灶 id、任务数、每个任务的 RecipeIds、Pin 的 ItemId/Count、任务 Count。漏 Pin 会导致同菜谱不同食材不刷新。

`StationExtras.Queue` 改为 `IReadOnlyList<QueueJob>`。测试用 `QueueJob.Recipe` / `StationExtras.FromRecipeIds`。`CookWarmUp.cs` 与全部 `new StationExtras(..., int[])` 一起改。

`CookQueue.Remove(stove, recipeId)` 仅作为 `Press` 取消的实现细节（内部转第一个匹配非钉死 `RemoveAt`）。开灶成功路径禁止调用。

## 6. 开灶时序

### 6.1 N = 1（含不显示次数器）

不碰 `#cookBtn`。游戏自己开灶。不 Prepend。

### 6.2 N > 1

并进现有 `delegate(doc)` 的捕获阶段 `click`（`page.js:385-397`），不要再绑一个监听。

1. `e.target.closest('#cookBtn')` 才处理。按钮 `disabled` 则不管。
2. `station.chainN <= 1` 或 `overlay.chainMax < 2`：不管。
3. **`isBusy`：不管（不 preventDefault）**，让游戏原按钮开灶。避免「桥正忙、游戏也被拦、什么都不发生」。
4. 否则：`preventDefault` + `stopImmediatePropagation`；**立刻把 `station.chainN = 1`**（选定：发送当下复位，插件随后 `cook.click()` 不会再进 chain）；`sendAction('chain|' + n)`，`n` 为复位前的总锅数。
5. C# `PressChain(n)` 必须走现有 `Press()`（失败也 `Status`，解开 busy）。同一 `Handle` 内顺序：
   1. 读厨房。
   2. 不满足「空闲、有灶、非火锅」→ Status 失败，**不** Prepend、**不** AskToStart。
   3. 算 Pin / RecipeIds（当前锅，ItemId 合并升序；预览与 `QueuedPot` 相同过滤：RecipeId≠0 且非 DarkFood，且能在 Book 解析）。
   4. `QueuedPot` 不满足（锅空 / 已在煮 / 有黑暗料理 / 预览空）→ Status 失败，不改队列。次数器本不该出现。
   5. `remaining = min(n-1, ExtraCopies(...), Limit - Occupied)`。`remaining > 0` 才 Prepend。
   6. **AskToStart(stoveId, QueuedPot)**（第 1 锅已在锅里）。
   7. Status：未截断用 `Chained(remaining)`；截断用 `ChainCapped`（含实际 remaining 和原因：队列满或食材不够）；remaining=0 用「只做这一锅」那条（队列满或不够再做）。
   8. Refresh。
6. overlay 带 start token。`pressStart`：`lettingStart=true` 后 `cook.click()`，`finally` 清掉。因步骤 4 已把 N 置 1，即使忘记 `lettingStart` 也不会二次 chain；`lettingStart` 仍保留，作为双保险。
7. 关界面会清 start token（现有逻辑）。`IdleStoves` 要求锅空，**不会**接手还满着的第 1 锅。此时：锅还在、队列已有 N-1，玩家须再打开点开始烹饪（次数器应为 1）。

`#cookBtn` 用户手势若实际走 `mousedown`/`pointerup` 才开灶：拦截改绑那个事件，并在实现笔记里写实测结果。未证实前按 `click` 做。

### 6.3 ExtraCopies / chainMax

禁止 `floor(件数 / 需求)`。

`ExtraCopies(kitchen, stoveId, pin)`：

1. 从 `Reservation.Of(kitchen, queue, ...).Left` 出发——这已扣掉**所有灶**队列留料。
2. 把**本灶**队列占用的库存加回去（连做要插队抢走本灶原留料）。实现：对 `queue.For(stoveId)` 的每锅 `NextPot`/`Pots` takes，把那些 Take 的单位加回 Left 的 Stock；或先算「无本灶队列」的 Reservation。不得把其他灶的留料加回。
3. 在这份库存上循环：`PlanPinned` 成功则 `Without`，copies++，直到失败或 copies 到 `Limit - Occupied`。
4. 用当前灶 `SlotsByUnit` 算 `CookRun.Slots`；`Slots > stove.MaxFood` 视为这次失败。

`chainMax = 1 + ExtraCopies`。`< 2` 不画次数器。

`Kitchen.Stock` 本就不含锅内、不含锁定（`GameCooking.cs:385-399`）。不要再减 `stove.Pot`。

测试：「Pin=5 肉、一堆 10、无 Stacking → ExtraCopies=1 不是 2」。灶 B 已留最后一份该食材时，灶 A 的 chainMax 不得把它算进去。

### 6.4 失败表

| 情况 | 队列 | 第 1 锅 |
| --- | --- | --- |
| isBusy 时点开始烹饪 | 不变 | 游戏原按钮开灶（不拦截） |
| 无灶 / 已在煮 / 锅空 | 不变 | 不开（QueuedPot 不满足） |
| 火锅 / 黑暗料理 / RecipeIds 无法解析 | 不变 | 不开 |
| remaining 截到 0 | 不变 | AskToStart，toast 只做这一锅 |
| ExtraCopies=0 | 次数器不出现 | N=1 路径 |
| start token 过期或关界面 | 已 Prepend 的仍在 | 须再打开手动点开始烹饪 |
| 校验失败 | 不 Prepend（先校验再改队列） | 仅当 QueuedPot 满足才 AskToStart |

## 7. 留料与自动烹饪

### 7.1 下标对照（写死）

| 调用方 | 下标 | 长度 |
| --- | --- | --- |
| `overlay.queue` / `unqueue` / `RemoveAt` / `queueCovered` | 任务下标 | 任务行数（x4 算 1） |
| Reservation 内部扣库存 | 按每个任务的 Count 连续 `PlanPinned`/`Plan` | 不对外 |
| `Reservation.NextPot(stove, jobIndex)` | 任务下标 | — |
| `Reservation.Pots(stove, jobIndex)` | 任务下标 | 内层长度 = 该任务 Count |

**禁止** `For(stove, int)` 同时服务锅序和任务序。删除草案里「Count 次独立 Plan、中间失败再往后仍试」的备选。

一个钉死任务的内部留料：从下一锅起连续 `PlanPinned`，**第一次 null 则该任务剩余全 null**（不再给后面 copies 占料）。与「下一锅不够则本轮不装这整行、行仍留着」一致。

`queueCovered[i] == true` ⇔ `NextPot(stove, i) != null`。

### 7.2 CookRun.PlanPinned

对每个 `PinNeed`，只匹配 `stack.ItemId == need.ItemId`。排序与 `Plan` 相同。复用 `Cover`。ByUse / SlotsByUnit 与 `Plan` 相同。

无 Stacking：`Cover`/`Without`/`MoveUnits` 仍是整堆。契约是 ItemId 钉死；件数可以大于 Pin 上的数字。有 Stacking 或 IsByUse 时按份。

### 7.3 QueueCook

`NextDishes` 遍历**任务**，不是 `0..Occupied`。

一轮装锅结果做成显式结构，不要把钉死 Pin 挂到每个 recipe 上再沿用「一道菜一份 takes」：

- **钉死**：`NextPot` 为 null → 本轮不装这行、**不进 ConsumeAt**、继续后面的任务。非 null 且 `Slots <= MaxFood` → 只装这一锅（`takes` 一次、`RecipeIds` 为该任务的列表），**结束本轮**。`Slots > MaxFood` 视为不够，同样跳过本轮、行留下。
- **菜谱**：现有一锅多道；`NextPot` 为 null 则 continue（行留下）。下一任务将是钉死则停止拼接。`used + slots > MaxFood` 对菜谱仍是 continue 试后面更小的；对钉死是整行跳过本轮。

开灶：钉死 **`MoveIn` 一次** Pin takes，再 `StartIds(book, 该任务 Recipe 列表)`，该任务进 `ConsumeAt` **一次**。不要对 `RecipeIds` 里每道菜各 MoveIn 一次。

`CanCook`：钉死检查每一个 `RecipeIds`（未解锁、灶不收、黑暗料理）→ 失败则本轮跳过该行。

`QueueTurn`：

```csharp
QueueTurn(..., IReadOnlyList<int> RecipeIds, IReadOnlyList<int> ConsumeAt, string Message)
```

`ConsumeAt`：本锅实际消耗的**任务下标**（装入的）。Waiting 为空列表。跳过的队头**不出现**在列表里。

`QueueCook.Run` 本地 queue 与 `CookSession.Take` 都调用 `queue.ConsumeAt(stoveId, turn.ConsumeAt)`。禁止 `foreach recipeId: Remove`。

回归：队头钉死下一锅不够 → 做后面的菜谱 → 队头钉死仍在（Count 不变）、被做的菜谱任务消失。

现有一锅多道黄金值（全是 Count=1 菜谱、中间无钉死）保持不变。

## 8. 界面

### 次数器

`.action-buttons` 里、`#cookBtn` 旁。`−  xN  +`，v1 中间数字不可点。样式贴近 `.ch-btn2`。不要用 `pageButton`（会带 `__chPress`）。

显示：`chainMax >= 2` 且未烹饪、锅非空、非火锅、QueuedPot 预览谓词成立。火锅 / 黑暗料理 / 锅空：**不画**，不加灰按钮。

Pin 签名变化 → N=1。chainMax 变小 → clamp。`!overlay.show` 或灶 id 变化 → N=1（`station` 跨 overlay 存活，必须自己复位）。关界面丢 N 是故意的：N 只修饰这一次点击。

一锅多道：xN 只指锅数。队列行列出这一锅里的菜名，xN 与菜名分开，避免「炒菜、汤 x4」读成汤做四份。

调味料若在锅里会进 Pin；次数器不出现时，队列行「需要」必须列出具体 Item+数量。

### 队列页

`overlay.queue` **只此一种形状**（禁止平行数组 `queuePins`）：

```json
"queue": [
  { "ids": [40, 41], "pinned": true, "count": 4, "pin": [{ "id": 5, "n": 1 }, { "id": 8, "n": 1 }] },
  { "ids": [12], "pinned": false, "count": 1 }
]
```

菜谱任务省略 `pin` 或 `[]`。钉死行用 `pin` 列需要的 Item，**不要**复用菜谱的类型 where（会显示「任意肉」）。

名称：整锅菜名（`QueueCook.Names(ids)`）+ 钉死 chip + 任务 Count>1 时 **`x{count}` 表示锅数**，不要再乘进 Names 里已有的 `Pork Rice x3`。格式：`Pork Rice, Stir Fry` 旁 chip `same ingredients` 再 `x4`。

移除：`unqueue|{index}`。钉死 x4 点一次变 x3。角标与 `queueFull` 用 **Occupied**（占格），与「最多 20」公开说明一致。

`queueCovered` 与 `queue` 等长，按任务、看下一锅。

### 文案分层

**`Texts.Page`（page.js `say()`）**

| 键 | 英文 | 中文 |
| --- | --- | --- |
| 次数器中间 | `x{0}` | `x{0}` |
| `queuePinned` | `same ingredients` | `同样食材` |
| `queueNote` 追加 | `A line marked same ingredients uses the exact food from that pot. Remove takes off one pot.` | `带「同样食材」的一行会按那口锅里的具体食材做。点「移除」会少一锅。` |

英文须过 `TextsTests` ASCII 规则；chip 小写，对齐 `waiting` / `short of food`。

**`Phrase` 字段（C# `Status` toast，不要放进 Page）**

| 键 | 英文 | 中文 |
| --- | --- | --- |
| `Chained` | `Queued {0} more of this pot with the same ingredients.` | `已用同样食材再排 {0} 锅。` |
| `ChainCappedFull` | `Queued {0} more of this pot with the same ingredients. The queue is full.` | `已用同样食材再排 {0} 锅。队列已满。` |
| `ChainCappedFood` | `Queued {0} more of this pot with the same ingredients. Not enough fresh food for more.` | `已用同样食材再排 {0} 锅。新鲜食材不够再做更多。` |
| `ChainOnlyThis` | `The queue is full. This pot will cook once.` / 食材不够再做时用对应句 | `队列已满，只做这一锅。` / `新鲜食材不够再做更多，只做这一锅。` |
| `ChainFailed` | `Couldn't queue more of this pot. Press Start Cooking again.` | `没能按同样食材连做。请再点「开始烹饪」。` |

`{0}` 始终是 **remaining（已入队的锅数）**，不是次数器上的 N。未截断只用 `Chained`；截断只用对应 Capped；remaining=0 用 OnlyThis。不要将来时 Will cook。

`queueNone` 不动。不要 toast「已跳过剩余 N 锅」。

实现后 README / NEXUS（发版本时，非第一批代码）须改「排队留好的食材谁也不会用」：同一灶上后来的连做会先用。三件事分开写：排队=按菜谱（通用可换类型）；连做=按这口锅具体食材、先做；重做=按上次菜谱再配。

## 9. 页面协议

```
chain|{n}        n 总锅数，整数 >= 2
unqueue|{index}  0-based 任务下标；必须允许 0
queue|{recipeId} 不变
```

`TryIndex`：`int.TryParse` 且 `index >= 0`（可再拒绝 `>= Limit` 的过大值，出界由 C# toast、不改队列）。**禁止** `unqueue` 走 `TryId`。`PageCommand.Unqueue` 字段改名为 `Index`。

`chain|1`、非法、缺参数 → 解析为 null（与现在失败一致）。

测试：`unqueue|0` 成功；`unqueue|-1` / 缺参数为 null。不要把 `unqueue|0` 放进非法 InlineData。补「点队头移除」的 PageScript，避免 `unqueue|1` 碰巧绿。

## 10. Overlay

- `chainMax`：不能连做时为 1 或不写。
- `queue`：第 8 节对象数组。
- `queueFull`：`Occupied >= Limit`（不是任务条数）。
- `queueCovered`：与 queue 等长，`NextPot != null`。
- 标签角标：占格之和。

`OverlayDelta` 只压缩 `book`，queue 走整串比较。不要写死旧 `[1,2]` 字符串快照。

## 11. 边界

| 场景 | 行为 |
| --- | --- |
| 火锅 | 不显示次数器 |
| 黑暗料理 / 预览空 | 不显示 |
| 一锅多道 | 一个钉死任务；xN 指锅；不拼下一条 |
| 通用菜谱 | Pin 锁 ItemId；StartIds 仍带同 Tags 各档 |
| 库存中途不够 | 行留下、chip 食材不足、Count 不变、先做后面 |
| 无燃料/电力 | 现有 QueueNoHeat |
| 自动收菜 | 现有；菜还在灶里则不 idle |
| 已有本灶菜谱队列 | 钉死插队头；本灶原留料被抢走，那些行可变「食材不足」 |
| 其他灶已留 | ExtraCopies / 留料不抢 |
| 队列 18/20，模拟还够 4 份，N=5 | remaining=2 |
| 锁定物品 | Stock 已排除 |
| 无 Stacking 整堆 | ExtraCopies 按 PlanPinned 模拟；后续锅件数可能大于第一锅 Pin 数字 |
| 关界面 | 已入队钉死照做；满着的第 1 锅须再打开点开始 |
| Repeat last | 不改 |
| 退出游戏 | 队列清空 |

## 12. 测试计划

`dotnet test tests/CookingHub.Tests/CookingHub.Tests.csproj`。

**CookQueue**：Prepend 插队头；相同 Pin 合并 Count 与 Limit 公式；Occupied 按 Count；RemoveAt/ConsumeAt 减 Count；跳过队头再 ConsumeAt 第二条（队头仍在）；Add(recipeId) 仍追加菜谱任务。

**PlanPinned**：只拿指定 ItemId；同类型其他物品不动；不够返回 null。

**Reservation**：队头钉死先扣具体食材；Count=3 扣 3 份、第 3 份不够时前 2 份仍占料、第 3 起全 null；`queueCovered` 用任务下标（钉死 x4 后面一条菜谱，covered[1] 是那条菜谱不是钉死第 2 锅）；其他灶留料不被本灶 ExtraCopies 算进去。

**QueueCook**：钉死 MoveIn 一次；原子不拼后面菜谱；下一锅不够 → 做后面菜谱、钉死行仍在；菜谱碰到钉死停止拼接；超 MaxFood 钉死本轮跳过、后面菜谱仍做；StartIds 通用菜带各档；多灶 Run 本地 ConsumeAt（灶 A 钉死 ids[40,41] 后灶 B 的 41 菜谱任务仍在）。现有一锅多道黄金值保持。

**chainMax**：一堆 10、Pin=5、无 Stacking → ExtraCopies=1；min(模拟份数, 空位)。

**PageCommand / PageScript**：`chain|5`；`chain|1` 为 null；`unqueue|0`；`chainMax>=2` 才画次数器；烹饪中/锅空/火锅不画；`queueFull` 按占格。

**拦截**：FakePage 须补 `preventDefault` / `stopImmediatePropagation`、capture 中止、`cook.click` 同时计数并 dispatch，才能测 N=1 用户点增加 cookPresses、N>1 第一次不增加只发 chain、start token 那次才增加。补不齐则拦截标手工冒烟，**不得**把「N=1 不拦截」写成已测。busy 时 N>1 不得吞成什么都不做。

**文案**：新 Page 键与 Phrase 过 `TextsTests` / `TextsCheckTests`（中英占位符数量一致；En ASCII；`queuePinned` 英文不能是汉字）。

**回归**：`QueueCookTests` tag 各档、缺料跳过、无燃料；`ReservationTests` 按份/整堆；`CookQueueTests` 满 20、跨灶；`CookRunTests` 不碰已留料；`PageScriptTests` start token 按一次；`OverlayPrintTests` 排队改变 print。

手工冒烟：通用菜谱放 A+B，库存另有同类型 C，N=3，后两锅仍是 A+B；已有排队时连做插在前面；点开始后立刻关界面，第 1 锅停着、队列有剩余。

## 13. 改动文件

| 文件 | 改动 |
| --- | --- |
| `Core/QueueJob.cs` | 新建 |
| `Core/CookQueue.cs` | 任务 API、ConsumeAt |
| `Core/CookRun.cs` | PlanPinned |
| `Core/Reservation.cs` | 按任务；NextPot / Pots |
| `Core/QueueCook.cs` | 原子钉死、ConsumeAt、一轮 MoveIn 一次 |
| `Core/CookView.cs` | chainMax、queue 对象、queueFull=Occupied、StationExtras |
| `Core/PageCommand.cs` | chain、TryIndex、Unqueue.Index |
| `Core/Texts.cs` | Page 键 + Phrase |
| `Core/OverlayPrint.cs` | 指纹含 Pin |
| `Core/CookWarmUp.cs` | StationExtras 签名 |
| `Adapters/CookSession.cs` | PressChain、Take 用 ConsumeAt |
| `page.js` | 次数器、delegate 拦截、队列行 |
| `tests/**`、`FakePage.js` | 上节 |
| README / NEXUS / CHANGELOG | 发版本时，用户确认后再改 |

## 14. 风险与回滚

| 风险 | 缓解 |
| --- | --- |
| 游戏不靠 click 开灶 | 实现时先在真机确认；改绑实际事件 |
| busy 吞点击 | isBusy 不拦截 |
| 二次 chain | 发送当下 N=1 + lettingStart |
| 整堆导致 chainMax 骗人 | ExtraCopies 用 PlanPinned 模拟 |
| 下标错位 | 禁止 For(int) 一身兼两职；ConsumeAt 降序 |
| 钉死一锅多道搬两次料 | 一轮 MoveIn 一次 |

回滚：还原分支。队列仅内存。

## 15. 实现顺序（单 PR 内提交切片）

1. `QueueJob` + `CookQueue`（Occupied / Prepend / RemoveAt / ConsumeAt）+ `CookQueueTests`，含「跳过队头再删第二条」。
2. `PlanPinned` + Reservation 两个查询 + 测试（Count=3、covered 任务下标、跨灶不抢）。
3. `QueueCook` 原子 / 停止拼接 / `ConsumeAt`；`Run` 与 `Take` 同一组下标。回归一锅多道黄金值。
4. Overlay 对象、`TryIndex`、`queueFull`、次数器 UI（先不拦截）。
5. `PressChain` + delegate 拦截 + FakePage 事件（或明确降级不测拦截）。
6. 文案与 Changelog（发版本时）。

## 16. PR Plan

**PR 1：钉死当前锅并连做 N 次**

- 依赖：无
- 一次落地，避免 page 协议与 CookQueue 签名跨 PR 半残。

## 17. 验收

1. 精确菜谱：锅外按模拟还够时出现次数器；N=3 → 当前锅 + 队列钉死 x2；后两锅 ItemId 与第一锅相同。
2. 通用菜谱：锅里 A+B，库存另有同类型 C；后两锅仍是 A+B。
3. N=1：不拦截、无新队列条目。
4. 已有菜谱队列：钉死在队头；本灶原条目可变「食材不足」。
5. 一锅两道：一条钉死含两道 ids；下一轮不把队里下一道菜谱塞进同一锅；MoveIn 一次。
6. 钉死不够：行还在、Count 不变、chip 食材不足、后面的菜谱会做。
7. `unqueue|0` 能去掉队头。
8. 现有单元测试改编后通过。

## 18. 开放问题

无产品选择未决。实现时唯一待实测：`#cookBtn` 用户手势是否仅为 `click`。若不是，改绑事件，不改其余契约。
