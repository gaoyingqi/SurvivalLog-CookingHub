# 钉死当前锅并连做 N 次 Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** 锅里已放好的具体食材可以选烹饪次数：第 1 锅马上做，后面 N-1 锅作为钉死任务插到该灶队列头，通用菜谱也不换同类型其他食物。

**Architecture:** `CookQueue` 从 `IReadOnlyList<int>` 升级为 `QueueJob` 列表（菜谱任务或钉死锅）。留料按任务查询 `NextPot`/`Pots`。`QueueCook` 对钉死整锅原子、一轮 `MoveIn` 一次。次数器在 `#cookBtn` 旁；N>1 捕获拦截后 `PressChain` 快照锅、Prepend、`AskToStart(QueuedPot)`。

**Tech Stack:** C# / xunit（`tests/CookingHub.Tests`）、嵌入的 `page.js`、BepInEx 模组。验证命令：`dotnet test tests/CookingHub.Tests/CookingHub.Tests.csproj`

**Spec:** `docs/superpowers/specs/2026-12-21-pot-chain-cook-design.md`（评审后修订版）。有冲突时以 spec 为准。

## Global Constraints

- 语言：代码注释用简体中文；界面英+中，英文须 ASCII（`TextsTests`）。
- N=1：不拦截 `#cookBtn`、不往队列加条目。
- 钉死按 ItemId，不按食材类型替换。
- 占格 = Σ `QueueJob.Count`，上限 `CookQueue.Limit`（20）。`queueFull` 用 Occupied。
- 食材不够：钉死行留下、Count 不变、chip 食材不足、先做后面的。
- `unqueue|{index}` 允许 0：独立 `TryIndex`，禁止复用 `TryId`。
- 消耗队列：`ConsumeAt` 任务下标从大到小。禁止开灶成功路径 `Remove(recipeId)`。禁止 `for _ in count: Consume(0)`。
- Reservation 按任务下标对外；禁止 `For(stove,int)` 同时当锅序。
- 钉死一轮只 `MoveIn` 一次 Pin。
- ExtraCopies 用连续 `PlanPinned`+`Without` 模拟，不用 `floor(件数/需求)`；扣其他灶留料，加回本灶队列（连做会插队）。
- 无 Stacking = 整堆；有 Stacking / IsByUse = 按份。
- TDD：先写失败测试，看它红，再写最少实现。
- 核心流程入口（页面命令、开灶、MoveIn）打 debug 日志：基本信息、成功失败、异常。
- 不要改 README/NEXUS/CHANGELOG（发版本另做）。不要改游戏程序集。队列不落盘。
- 提交信息英文、一行、与仓库现有风格接近（例如 `Queue jobs can pin a pot's exact ingredients`）。
- 工作目录：仓库根 `/Volumes/work/third/SurvivalLog-CookingHub`。分支：`feat/pot-chain-cook`（不要提交到 `main`）。

---

## File structure

| 文件 | 职责 |
| --- | --- |
| `src/CookingHub/Core/QueueJob.cs` | `PinNeed`、`QueueJob`、工厂 `Recipe`/`Pinned` |
| `src/CookingHub/Core/CookQueue.cs` | 任务列表、Occupied、Prepend、RemoveAt、ConsumeAt |
| `src/CookingHub/Core/CookRun.cs` | `PlanPinned`、`ExtraCopies`、`ChainMax` |
| `src/CookingHub/Core/Reservation.cs` | 按任务留料；`NextPot`/`Pots` |
| `src/CookingHub/Core/QueueCook.cs` | 原子钉死、`QueueTurn.ConsumeAt` |
| `src/CookingHub/Core/CookView.cs` | chainMax、queue 对象、queueFull=Occupied |
| `src/CookingHub/Core/PageCommand.cs` | `chain|{n}`、`unqueue|{index}` |
| `src/CookingHub/Core/Texts.cs` | Page 键 + Phrase toast |
| `src/CookingHub/Core/OverlayPrint.cs` | 队列指纹含 Pin |
| `src/CookingHub/Core/CookWarmUp.cs` | StationExtras 新签名 |
| `src/CookingHub/Adapters/CookSession.cs` | PressChain、Take 用 ConsumeAt |
| `src/CookingHub/page.js` | 次数器、delegate 拦截、队列行 |
| `tests/CookingHub.Tests/*` | 各任务所列测试 |

`StationExtras.Queue` 在 Task 1–3 仍可从 jobs 投影成「每任务一个主 recipeId」，Task 4 再改成 `IReadOnlyList<QueueJob>`。

---

### Task 1: QueueJob + CookQueue 任务化

**Files:**
- Create: `src/CookingHub/Core/QueueJob.cs`
- Modify: `src/CookingHub/Core/CookQueue.cs`
- Modify: 所有编译期用到 `CookQueue.For` 当 `IReadOnlyList<int>` 的调用点，改为 `job.RecipeIds[0]`（Count=1 菜谱路径）：`Reservation.cs`、`QueueCook.cs`、`CookSession.cs`、`CookView.cs`（StationExtras 暂仍 `IReadOnlyList<int>`，由 session 投影）、`OverlayPrint.cs`、`CookWarmUp.cs`、现有测试
- Test: `tests/CookingHub.Tests/CookQueueTests.cs`（扩展，不改现有黄金文案）

**Interfaces:**
- Produces:
```csharp
public sealed record PinNeed(int ItemId, int Count);
public sealed record QueueJob(IReadOnlyList<int> RecipeIds, IReadOnlyList<PinNeed>? Pin = null, int Count = 1)
{
    public bool IsPinned => Pin is { Count: > 0 }; // Pin 条目数，不是锅数
    public int Slots => Count;
    public static QueueJob Recipe(int recipeId); // Count=1, Pin=null, RecipeIds=[recipeId]
    public static QueueJob Pinned(IReadOnlyList<int> recipeIds, IReadOnlyList<PinNeed> pin, int count = 1);
    // Pinned：按 ItemId 升序合并；非法参数 throw ArgumentException
}
public sealed record CookQueue(IReadOnlyDictionary<long, IReadOnlyList<QueueJob>> ByStove)
{
    public IReadOnlyList<QueueJob> For(long stoveId);
    public int Occupied(long stoveId); // Σ Count
    public bool IsFull(long stoveId);  // Occupied >= Limit
    public CookQueue Add(long stoveId, int recipeId); // 追加 Recipe(id)；满则 this
    public CookQueue Prepend(long stoveId, QueueJob job);
    public CookQueue RemoveAt(long stoveId, int index); // Count>1 则减 1
    public CookQueue ConsumeAt(long stoveId, IReadOnlyList<int> jobIndexes); // 下标从大到小各 RemoveAt 一次
    public CookQueue Remove(long stoveId, int recipeId); // 第一个 !IsPinned && RecipeIds[0]==id，内部 RemoveAt；开灶路径不要用
}
```
- `Prepend`：队头同一钉死（Pin 序列与 RecipeIds 序列相等）则 Count = `min(old.Count+job.Count, old.Count+Limit-Occupied)`（Occupied 含 old）；否则插入，Count 截到 `Limit-Occupied`，截完 0 则 this。
- `Press` 取消排队仍走 `Remove(recipeId)`。`IsFull`/`Add` 用 Occupied。
- OverlayPrint 指纹：灶 id、任务数、每个任务 RecipeIds、Pin ItemId/Count、任务 Count。
- Reservation/QueueCook 本任务只按「每个 job 一道菜谱、RecipeIds[0]、Count 当 1 条 Reservation 槽」编译通过。Count>1 钉死的留料/开灶在 Task 2–3。

- [ ] **Step 1: 写失败测试（先不要改生产代码）**

在 `CookQueueTests.cs` 增加（沿用现有 `Stove`/`OtherStove`/`PorkRice`/`StirFry`/`Plenty`）：

```csharp
[Fact]
public void Prepend_puts_a_pinned_job_in_front_of_queued_recipes()
{
    var pin = QueueJob.Pinned(new[] { PorkRice }, new[] { new PinNeed(Rice, 1), new PinNeed(Pork, 1) }, count: 2);
    var queue = CookQueue.Empty.Add(Stove, StirFry).Prepend(Stove, pin);

    Assert.Equal(3, queue.Occupied(Stove));
    Assert.True(queue.For(Stove)[0].IsPinned);
    Assert.Equal(2, queue.For(Stove)[0].Count);
    Assert.Equal(StirFry, queue.For(Stove)[1].RecipeIds[0]);
}

[Fact]
public void Prepend_merges_the_same_pin_on_the_front_and_caps_at_the_limit()
{
    var pin = QueueJob.Pinned(new[] { PorkRice }, new[] { new PinNeed(Rice, 1) }, count: 3);
    var queue = Enumerable.Range(0, 18).Aggregate(CookQueue.Empty, (q, _) => q.Add(Stove, StirFry));
    queue = queue.Prepend(Stove, pin).Prepend(Stove, pin);

    Assert.Equal(CookQueue.Limit, queue.Occupied(Stove));
    Assert.Equal(2, queue.For(Stove)[0].Count); // 18+3 截成 2，再合并加 0
}

[Fact]
public void ConsumeAt_skips_the_front_job_when_its_index_is_omitted()
{
    var queue = CookQueue.Empty.Add(Stove, StirFry).Add(Stove, PorkRice);
    var after = queue.ConsumeAt(Stove, new[] { 1 });

    Assert.Equal(StirFry, after.For(Stove)[0].RecipeIds[0]);
    Assert.Single(after.For(Stove));
}

[Fact]
public void RemoveAt_decrements_a_pinned_count()
{
    var pin = QueueJob.Pinned(new[] { PorkRice }, new[] { new PinNeed(Rice, 1) }, count: 3);
    var queue = CookQueue.Empty.Prepend(Stove, pin).RemoveAt(Stove, 0);

    Assert.Equal(2, queue.For(Stove)[0].Count);
}
```

把现有 `Assert.Equal(new[] { PorkRice, StirFry }, queue.For(Stove))` 改成比 `RecipeIds[0]` 序列，或加测试辅助 `Ids(queue, stove)`。满队列测试改为 `Occupied == Limit`。`DoesNotContain(StirFry, after.For(Stove))` 改为 jobs 的 RecipeIds[0]。

- [ ] **Step 2: 跑测试确认失败**

Run: `dotnet test tests/CookingHub.Tests/CookingHub.Tests.csproj --filter CookQueueTests`
Expected: 新测试编译失败或断言失败（还没有 QueueJob/Prepend）。

- [ ] **Step 3: 最小实现让测试过**

实现 `QueueJob`/`CookQueue` 如上。更新 Reservation：`foreach (var job in queue.For(stoveId))` 对 `job.RecipeIds[0]` 调一次 `Plan`（与现在一条 id 一次 Plan 相同）。QueueCook.NextDishes 用 `queued[index].RecipeIds[0]`。CookSession overlay 投影：`_queue.For(id).Select(j => j.RecipeIds[0]).ToList()`。`Take` 暂仍按 recipeId Remove——**本任务不要改 Take 的删除策略**（Task 3 改 ConsumeAt）。`Remove(recipeId)` 保留给 Press。

- [ ] **Step 4: 跑测试**

Run: `dotnet test tests/CookingHub.Tests/CookingHub.Tests.csproj`
Expected: 全绿。现有 QueueCook/Reservation 黄金值不变。

- [ ] **Step 5: Commit**

```bash
git add src/CookingHub/Core/QueueJob.cs src/CookingHub/Core/CookQueue.cs src/CookingHub/Core/Reservation.cs src/CookingHub/Core/QueueCook.cs src/CookingHub/Core/OverlayPrint.cs src/CookingHub/Core/CookView.cs src/CookingHub/Core/CookWarmUp.cs src/CookingHub/Adapters/CookSession.cs tests/CookingHub.Tests
git commit -m "Queue entries are jobs so a pot can be pinned"
```

---

### Task 2: PlanPinned + Reservation 按任务

**Files:**
- Modify: `src/CookingHub/Core/CookRun.cs`（`PlanPinned`、`ExtraCopies`、`ChainMax`）
- Modify: `src/CookingHub/Core/Reservation.cs`
- Test: `tests/CookingHub.Tests/ReservationTests.cs`、新建或同文件加 PlanPinned/ExtraCopies 用例；可放在 `CookRunTests.cs`

**Interfaces:**
- Consumes: Task 1 的 `QueueJob`/`CookQueue.For`
- Produces:
```csharp
// CookRun
public static IReadOnlyList<Take>? PlanPinned(Kitchen kitchen, IReadOnlyList<PinNeed> pin, bool isSpoilingFirst);
public static int ExtraCopies(Kitchen kitchen, CookQueue queue, long stoveId, IReadOnlyList<PinNeed> pin, bool isSpoilingFirst, bool isByUnit, int maxFood);
public static int ChainMax(...) => 1 + ExtraCopies(...);
```
- `PlanPinned`：每个 PinNeed 只匹配 `stack.ItemId == need.ItemId`；排序/Cover 与 `Plan` 相同。
- `ExtraCopies`：从 `Reservation.Of` 的 Left 出发（已扣所有灶），把**本灶** `Pots` 的 takes 加回库存，再循环 PlanPinned+Without+Slots≤maxFood，直到失败。不要 `floor(件数/需求)`。不要再减 stove.Pot。
- Reservation：
```csharp
public IReadOnlyList<Take>? NextPot(long stoveId, int jobIndex);
public IReadOnlyList<IReadOnlyList<Take>?> Pots(long stoveId, int jobIndex); // 长度=该任务 Count
```
删除或把旧 `For(stove,index)` 变成 `NextPot` 的别名（XML 注明任务下标、该任务下一锅）。内部：每个任务连续 Plan/PlanPinned，`Count` 次；**第一次 null 则该任务剩余全 null**。菜谱任务每次对 `RecipeIds[0]` Plan；钉死每次 PlanPinned。

- [ ] **Step 1: 失败测试**

```csharp
[Fact]
public void PlanPinned_takes_only_that_item_not_another_of_the_same_type()
{
    var kitchen = new FakeGame { Stock = { S(1, Wheat), S(2, Pork), S(3, Rice) } }.Kitchen();
    var takes = CookRun.PlanPinned(kitchen, new[] { new PinNeed(Rice, 1), new PinNeed(Pork, 1) }, true);

    Assert.Equal(new long[] { 2, 3 }, takes!.Select(t => t.InstanceId).OrderBy(id => id));
}

[Fact]
public void ExtraCopies_is_one_when_a_whole_stack_covers_the_pin_twice_on_paper()
{
    var kitchen = new FakeGame { Stock = { S(1, Rice, count: 10), S(2, Pork, count: 10) } }.Kitchen();
    var pin = new[] { new PinNeed(Rice, 5), new PinNeed(Pork, 5) };
    var copies = CookRun.ExtraCopies(kitchen, CookQueue.Empty, 800, pin, true, isByUnit: false, maxFood: 8);

    Assert.Equal(1, copies); // 无 Stacking 第一次把整堆 10 留走
}

[Fact]
public void Queue_covered_uses_job_index_not_expanded_pots()
{
    var kitchen = new FakeGame { Stock = { S(1, Rice, count: 4), S(2, Pork, count: 4) }, SlotsByUnit = true }.Kitchen();
    var pin = QueueJob.Pinned(new[] { PorkRice }, new[] { new PinNeed(Rice, 1), new PinNeed(Pork, 1) }, 4);
    var queue = CookQueue.Empty.Prepend(800, pin).Add(800, StirFry);
    var reservation = Reservation.Of(kitchen, queue, true, isByUnit: true);

    Assert.NotNull(reservation.NextPot(800, 0));
    Assert.Null(reservation.NextPot(800, 1)); // StirFry 没有小麦；不要读成钉死第 2 锅
    Assert.Equal(4, reservation.Pots(800, 0).Count);
}

[Fact]
public void ExtraCopies_ignores_food_another_stove_already_reserved()
{
    var kitchen = new FakeGame { Stock = { S(1, Rice), S(2, Pork) }, SlotsByUnit = true }.Kitchen();
    var queue = CookQueue.Empty.Add(801, PorkRice);
    var pin = new[] { new PinNeed(Rice, 1), new PinNeed(Pork, 1) };

    Assert.Equal(0, CookRun.ExtraCopies(kitchen, queue, 800, pin, true, true, 8));
}
```

现有 `reservation.For(Kitchen, 0)` 测试：若 For 改为 NextPot 别名且菜谱 Count=1，黄金值保持。

- [ ] **Step 2: 跑测试确认失败**

Run: `dotnet test tests/CookingHub.Tests/CookingHub.Tests.csproj --filter "ReservationTests|CookRunTests"`

- [ ] **Step 3: 实现 PlanPinned / ExtraCopies / NextPot / Pots**

`Cover`/`Ordered` 已是 CookRun 私有方法，PlanPinned 放在同一文件。Reservation.Without 复用。

- [ ] **Step 4: 全量测试**

Run: `dotnet test tests/CookingHub.Tests/CookingHub.Tests.csproj`

- [ ] **Step 5: Commit**

```bash
git commit -m "Reserve pinned pots by exact item id"
```

---

### Task 3: QueueCook 原子钉死 + ConsumeAt

**Files:**
- Modify: `src/CookingHub/Core/QueueCook.cs`
- Modify: `src/CookingHub/Adapters/CookSession.cs`（`Take` 与 `Run` 都用 `ConsumeAt`）
- Test: `tests/CookingHub.Tests/QueueCookTests.cs`

**Interfaces:**
- Consumes: Task 1–2
- Produces:
```csharp
public sealed record QueueTurn(long StoveId, QueueStep Step, IReadOnlyList<int> RecipeIds, IReadOnlyList<int> ConsumeAt, string Message);
```
Waiting 的 ConsumeAt 为空列表。

`NextDishes` 遍历**任务**：
- 钉死：`NextPot==null` 或 `Slots>MaxFood` → 本轮不装、不进 ConsumeAt、continue。否则只装这一锅（takes=NextPot，recipes=job.RecipeIds），结束本轮。
- 菜谱：现有一锅多道；下一任务将是钉死则停。null 则 continue。

钉死装锅：`MoveIn` **一次** Pin takes，再 `StartIds(book, 该任务 Recipe 列表)`，ConsumeAt 含该 **jobIndex 一次**。

`QueueCook.Run`：`queue = queue.ConsumeAt(turn.StoveId, turn.ConsumeAt)`，禁止 `Remove(recipeId)`。
`CookSession.Take`：同样 `ConsumeAt`。

- [ ] **Step 1: 失败测试**

```csharp
[Fact]
public void A_pinned_pot_moves_in_once_and_does_not_pack_the_next_recipe()
{
    var game = new FakeGame { IsStoveOpen = false, Level = Core.Kitchen.ShippedMultiPotLevel,
        Stock = { S(1, Rice), S(2, Pork), S(3, Wheat), S(4, Pork) } };
    game.AddIdle(Kitchen, "Kitchen Stove");
    var pin = QueueJob.Pinned(new[] { PorkRice }, new[] { new PinNeed(Rice, 1), new PinNeed(Pork, 1) });
    var queue = CookQueue.Empty.Prepend(Kitchen, pin).Add(Kitchen, StirFry);

    var turn = Assert.Single(Run(game, queue));

    Assert.Equal(new[] { PorkRice }, turn.RecipeIds);
    Assert.Equal(new[] { 0 }, turn.ConsumeAt);
    Assert.Equal(2, game.IdlePots[Kitchen].Count);
}

[Fact]
public void A_short_pinned_job_stays_and_the_next_recipe_cooks()
{
    var game = new FakeGame { IsStoveOpen = false, Stock = { S(1, Wheat), S(2, Pork) } };
    game.AddIdle(Kitchen, "Kitchen Stove");
    var pin = QueueJob.Pinned(new[] { PorkRice }, new[] { new PinNeed(Rice, 1), new PinNeed(Pork, 1) }, 4);
    var queue = CookQueue.Empty.Prepend(Kitchen, pin).Add(Kitchen, StirFry);

    var turn = Assert.Single(Run(game, queue));

    Assert.Equal(new[] { StirFry }, turn.RecipeIds);
    Assert.Equal(new[] { 1 }, turn.ConsumeAt);
}

[Fact]
public void A_pinned_tag_dish_starts_with_every_tier()
{
    var game = new FakeGame { IsStoveOpen = false, Stock = { S(1, Wheat), S(2, Pork) } };
    game.AddIdle(Kitchen, "Kitchen Stove");
    var pin = QueueJob.Pinned(new[] { StirFry }, new[] { new PinNeed(Wheat, 1), new PinNeed(Pork, 1) });
    Run(game, CookQueue.Empty.Prepend(Kitchen, pin));

    Assert.Equal(new[] { StirFry, FancyStirFry }, Assert.Single(game.Started).RecipeIds);
}
```

现有一锅多道黄金值（全是 Count=1 菜谱）必须仍过。`QueueTurn` 新参数导致现有 `new QueueTurn` 的测试编译失败时，给 ConsumeAt 默认空或改 Wait()。

- [ ] **Step 2: 跑测试确认失败**

Run: `dotnet test tests/CookingHub.Tests/CookingHub.Tests.csproj --filter QueueCookTests`

- [ ] **Step 3: 实现 NextDishes/Turn/Run/Take**

- [ ] **Step 4: 全量测试**

Run: `dotnet test tests/CookingHub.Tests/CookingHub.Tests.csproj`

- [ ] **Step 5: Commit**

```bash
git commit -m "Cook a pinned pot as one atomic fill"
```

---

### Task 4: Overlay、协议、次数器 UI（先不拦截）

**Files:**
- Modify: `src/CookingHub/Core/PageCommand.cs`
- Modify: `src/CookingHub/Core/Texts.cs`
- Modify: `src/CookingHub/Core/CookView.cs`
- Modify: `src/CookingHub/Adapters/CookSession.cs`（组 overlay 时传 jobs；chainMax）
- Modify: `src/CookingHub/page.js`（次数器、fillQueue 对象、unqueue 下标；**本任务不拦截 cookBtn**）
- Modify: `src/CookingHub/Core/CookWarmUp.cs`、`tests/CookingHub.Tests/PageScriptTests.cs`、`ParseTests.cs`、`FakePage.js`（queue 形状）、`TextsTests` 会自动扫新键
- `StationExtras`：`Queue` 改为 `IReadOnlyList<QueueJob>`；加 `FromRecipeIds`；`queueFull = Occupied>=Limit`；`chainMax` 写入 overlay

**Interfaces:**
```
chain|{n} n>=2
unqueue|{index} index>=0   // TryIndex，禁止 TryId
```
`PageCommand.Unqueue(int Index)`（字段改名）。

overlay.queue：
```json
{ "ids": [1], "pinned": false, "count": 1 }
{ "ids": [1], "pinned": true, "count": 4, "pin": [{ "id": 10, "n": 1 }, { "id": 20, "n": 1 }] }
```

Page 键：`chainTimes` `x{0}`/`x{0}`；`queuePinned` `same ingredients`/`同样食材`；`queueNote` 追加 spec 第 8 节英文+中文。

Phrase：`Chained`、`ChainCappedFull`、`ChainCappedFood`、`ChainOnlyThisFull`、`ChainOnlyThisFood`、`ChainFailed`（原文见 spec 第 8 节）。本任务可以只加字段，PressChain 在 Task 5 使用。

次数器：`.action-buttons` 里 `#cookBtn` 旁 `− xN +`，仅 `overlay.chainMax>=2` 且未烹饪、锅非空、非火锅。v1 中间不可点。Pin 签名变化或 `!overlay.show` 时 N=1。不要用 `pageButton`。

`chainMax`：`CookRun.ChainMax`；QueuedPot 不满足或火锅时为 1。

- [ ] **Step 1: 失败测试**

`ParseTests`：
```csharp
Assert.Equal(new PageCommand.Chain(5), PageCommand.Parse("slmod|cookinghub|chain|5"));
Assert.Equal(new PageCommand.Unqueue(0), PageCommand.Parse("slmod|cookinghub|unqueue|0"));
Assert.Null(PageCommand.Parse("slmod|cookinghub|chain|1"));
Assert.Null(PageCommand.Parse("slmod|cookinghub|unqueue|-1"));
```

`PageScriptTests`：Queued 页点队头发 `Unqueue(0)`；`chainMax>=2` 画出次数器；锅空/烹饪中不画；`queueFull` 在 Occupied=20（一条 Count=20 钉死）时藏排队按钮。改 fillQueue 读 `queue[i].ids[0]`。

- [ ] **Step 2: 跑测试确认失败**

Run: `dotnet test tests/CookingHub.Tests/CookingHub.Tests.csproj --filter "ParseTests|PageScriptTests|TextsTests"`

- [ ] **Step 3: 实现协议、overlay、page.js 次数器与队列行**

`queueCovered[i] = NextPot(stove,i)!=null`。角标用 Occupied。

- [ ] **Step 4: 全量测试**

Run: `dotnet test tests/CookingHub.Tests/CookingHub.Tests.csproj`

- [ ] **Step 5: Commit**

```bash
git commit -m "Show cook-count and pinned rows on the cooking screen"
```

---

### Task 5: PressChain + 捕获拦截

**Files:**
- Modify: `src/CookingHub/Adapters/CookSession.cs`
- Modify: `src/CookingHub/page.js`（并进现有 `delegate` 捕获 click）
- Modify: `tests/CookingHub.Tests/FakePage.js`（补 preventDefault/stopImmediatePropagation；`cook.click` 计数并 dispatch）
- Test: `PageScriptTests` 拦截；可加 `CookSession` 能测的纯函数已在 CookRun。PressChain 用 FakeGame 若没有 session 测试框架，则测 `CookQueue.Prepend`+`ExtraCopies` 的组合已在前序；本任务至少测 page：N>1 用户点 cook 发 `chain|5` 且第一次不增加 cookPresses；start token 后 cookPresses+1。busy 时不拦截。
- 若 FakePage 事件模型补齐成本过高：拦截标为手工冒烟，**不得**声称已测 N=1 不拦截；仍必须实现生产路径，并测 `PageCommand.Chain` 由 Handle 调用的 Prepend（抽 `CookQueue`/`CookRun` 的 PressChain 核心到 Core，例如 `CookQueue.TryChain`，CookSession 只读灶、AskToStart、Status）。

**推荐把纯逻辑放 Core，便于单测：**

```csharp
public readonly record struct ChainPlan(int Remaining, QueueJob? Job, string Message, bool StartThisPot);
public static ChainPlan PlanChain(Kitchen kitchen, CookQueue queue, long stoveId, int n, bool isSpoilingFirst, bool isChinese);
```

规则（spec 6.2–6.4）：先校验 QueuedPot/非火锅；算 Pin（锅内 ItemId 合并升序）与 RecipeIds（预览非 0、非 DarkFood、在 Book 内）；`remaining = min(n-1, ExtraCopies, Limit-Occupied)`；remaining>0 才带 Job；QueuedPot 满足则 StartThisPot=true。CookSession：Job 则 Prepend；StartThisPot 则 AskToStart；Status 用对应 Phrase。

page.js：
- `isBusy` 或 `chainN<=1` 或按钮 disabled：不 preventDefault。
- 否则 preventDefault+stopImmediatePropagation，立刻 `chainN=1`，`sendAction('chain|'+n)`。
- `pressStart`：`lettingStart=true` + try/finally 清掉后 `cook.click()`。

- [ ] **Step 1: 失败测试**

`PlanChain`：锅里 Rice+Pork 预览 PorkRice，库存按份还够 2 份，n=3 → Remaining=2、StartThisPot、Job.Count=2、Pin 为 Rice/Pork。

另一灶已留最后一份 → Remaining=0、仍 StartThisPot。

黑暗料理预览 → StartThisPot=false、不带 Job。

Page：N=5 点 cookBtn 发出 `chain|5`（FakePage 补齐后）。

- [ ] **Step 2: 跑测试确认失败**

- [ ] **Step 3: 实现 PlanChain、Handle Chain、delegate 拦截**

日志：`_log($"chain {n}: remaining={...} start={...}")` 成功失败都打。

- [ ] **Step 4: 全量测试**

Run: `dotnet test tests/CookingHub.Tests/CookingHub.Tests.csproj`

- [ ] **Step 5: Commit**

```bash
git commit -m "Chain-cook the open pot with the same ingredients"
```

---

## Spec coverage

| Spec 节 | 任务 |
| --- | --- |
| 5 数据模型 | 1 |
| 7.2 PlanPinned、6.3 ExtraCopies、7.1 下标 | 2 |
| 7.3 QueueCook、ConsumeAt、一轮 MoveIn | 3 |
| 8–10 UI/协议/overlay | 4 |
| 6 开灶时序、拦截、PressChain | 5 |
| 11 边界 | 2–5 测试 |
| 12 测试计划 | 各任务 Step 1 |
| README | 不做 |

## 手工冒烟（实现后、有游戏时）

通用菜谱放 A+B，库存另有同类型 C，N=3，后两锅仍是 A+B。已有排队时连做插队头。点开始后立刻关界面：第 1 锅停着、队列有剩余。确认 `#cookBtn` 是否只靠 click 开灶。
