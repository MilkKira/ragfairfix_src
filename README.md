# RagfairFix 排查与维护交接

## 当前状态

- 目标环境：SPT 4.0.13，.NET 9。
- 当前稳定版本：RagfairFix 1.6.0。
- 作者与 Mod GUID：`Mochix2Milk` / `com.ch46284.ragfair-fix`。
- 1.3.0 的逐次退还诊断日志已经从源码移除；已安装版本恢复为经过校验的 1.2.0 备份。
- 1.3.0 DLL 被保留为旁路文件 `RagfairFix.dll.1.3.0`，不会被 SPT 当作插件加载。
- 1.4.0 新增“手动下架后等 `Sell.ExpireSeconds` 到期即立即退还”的独立 Harmony 补丁（见下）。
- 1.5.0 新增“删除/上传档案后立即同步跳蚤报价缓存”的补丁（见下）。
- 1.6.0 新增“真实玩家购买玩家报价时，Ragman 成交邮件显示真实买家昵称”的补丁（见下）。
- 与 ProfileManager 插件（`com.Mochix2Neko.ProfileManager`）兼容：1.5.0 的缓存同步钩子与其删除/上传流程是配合关系，不冲突（见下）。

## 原始故障

跳蚤报价过期或手动下架后，SPT 在 `RagfairOfferService.ReturnUnsoldPlayerOffer(RagfairOffer)` 中使用报价的 `User.Id` 查找 PMC 档案。部分报价保存了失效或不匹配的 PMC ID，导致找不到档案，Ragman 无法退还物品；异常报价还可能影响同一批次其他过期报价的处理。

另一个独立问题是堆叠数量：退还前需要把根物品的 `StackObjectsCount` 恢复为 `OriginalStackObjectsCount`，否则可能按剩余或错误数量生成退还物品。

## 1.2.0 修复内容

### 运行时 Harmony 补丁

- `ReturnUnsoldPlayerOfferQuantityPatch`：在原方法执行前修正退还堆叠数量。
- `ReturnUnsoldPlayerOfferOwnerPatch`：
  - PMC ID 有效时放行原方法；
  - PMC ID 失效时用唯一匹配的 AID 恢复所有者；
  - 无法唯一确认所有者时跳过该孤儿报价，避免它中断其他报价的退还；
  - 只记录必要的修复、孤儿和异常告警，不记录每次退还的 BEGIN/END 快照。

补丁目标通过参数类型精确解析：

```text
SPTarkov.Server.Core.Services.RagfairOfferService
  ReturnUnsoldPlayerOffer(RagfairOffer) : void
```

### 安全启动清理

`StartupOrphanOfferCleanupService` 在 `OnLoadOrder.SaveCallbacks + 1` 执行：

- 只遍历已加载档案中的玩家跳蚤报价；
- 缺少 PMC 数据或 PMC ID 的档案直接跳过；
- 将报价所有者的 PMC ID/AID 修正为该报价所在档案的值；
- 只有实际发生修复时才调用 `SaveProfileAsync`；
- 单个档案失败不会中断其他档案；
- 不删除报价、物品、邮件或档案数据。

## 1.4.0 新增：手动下架后立即退还

### 行为

手动下架仍保留 `Sell.ExpireSeconds` 的原生等待期，报价在跳蚤上继续保留到 EndTime 到期（期间仍可能被购买）：

```text
手动下架
  -> FlagOfferForRemoval 把 EndTime 缩短为 now + Sell.ExpireSeconds
  -> 等待 EndTime 到期
  -> 下一次 RagfairServer 定时 Update 立即处理该报价（不再等批处理门槛）
  -> ReturnUnsoldPlayerOffer
  -> Ragman 邮件退还
```

与 1.2.0 的唯一区别：不再等 `ExpiredOfferThreshold`（默认 1400，SVM 预设为 60）个过期报价凑齐，报价一旦到期就随下一次跳蚤更新（`ragfair.json` 的 `runIntervalSeconds`，默认 8 秒）立即退还。

### 新增 Harmony 补丁（独立，不混入所有者/数量修复）

- `FlagOfferForRemovalPatch`：Postfix 挂 `RagfairController.FlagOfferForRemoval(MongoId offerId, MongoId sessionId)`。原方法把报价 EndTime 缩短为 now + `Sell.ExpireSeconds` 后，本补丁校验该报价确实存在于 session 玩家的档案报价列表、且是跳蚤缓存中的玩家报价，然后登记到待退还注册表。
- `ExpiredOfferThresholdBypassPatch`：Prefix 挂 `RagfairOfferService.EnoughExpiredOffersExistToProcess()`。存在已登记且 `EndTime <= now` 的下架报价时直接返回 true，跳过原生批处理门槛；报价已离开跳蚤缓存（售出/已退还/被移除）时自动清理登记项。

补丁目标通过参数类型精确解析：

```text
SPTarkov.Server.Core.Controllers.RagfairController
  FlagOfferForRemoval(MongoId, MongoId) : ItemEventRouterResponse
SPTarkov.Server.Core.Services.RagfairOfferService
  EnoughExpiredOffersExistToProcess() : bool
```

### 邮件生成、报价移除、失败回滚与幂等

- 邮件生成：不变，仍走原生 `ReturnUnsoldPlayerOffer` → `RagfairServerHelper.ReturnItems` → Ragman 邮件。
- 报价移除：不变，仍由原生 `RagfairOfferHolder.RemoveOffer` 与档案 `RagfairInfo.Offers` 移除。
- 失败回滚：若报价无法退还（例如所有者无法确认），原生流程跳过该报价；注册表会保留它并在下次更新重试，不删除物品或报价。若本功能的两个补丁任一无法注册（目标方法缺失等），其余现有补丁不受影响，回退到原生 `ExpiredOfferThreshold` 行为。
- 幂等：注册表按报价 ID 去重（`TryAdd`），重复下架调用不会重复登记；报价一旦离开跳蚤缓存即被清理；退还始终只由原生 `ReturnUnsoldPlayerOffer` 执行一次。

### 没有改变

- 没有把手动下架改成点击瞬间同步退还（报价仍保留到 `Sell.ExpireSeconds` 到期）。
- 没有绕过 `Sell.ExpireSeconds`。
- 没有删除无法确认归属的孤儿物品或报价。

## 1.5.0 新增：删除/上传后立即同步跳蚤报价缓存

### 背景

SPT 只在服务端启动后的第一次跳蚤更新把档案报价读入内存缓存 `RagfairOfferHolder`（`RagfairOfferService.AddPlayerOffers()`，一次性标志 `_playerOffersLoaded`）。ProfileManager 删除/上传档案只操作 `SaveServer`，不碰该缓存，因此此前删除后报价会一直挂在跳蚤上、上传后报价要等重启才注册。1.5.0 在 `SaveServer` 相关方法上挂独立补丁解决。

### 新增 Harmony 补丁

- `RemoveProfileOfferCleanupPatch`：挂 `SaveServer.RemoveProfile(MongoId)`（ProfileManager 删除、启动器删除都走这里）。前缀先抓取该档案 `RagfairInfo.Offers` 的报价 ID，后缀立即把这些报价从跳蚤缓存移除。
- `DeleteProfileByIdOfferCleanupPatch`：挂 `SaveServer.DeleteProfileById(MongoId)`（上传流程先删除旧档案走这里）。同样立即清掉旧档案的缓存报价，避免上传后残留旧报价对象。
- `AddProfileOfferRegisterPatch`：挂 `SaveServer.AddProfile(SptProfile)`（上传、新建档案都走这里）。后缀立即把该档案的报价注册进跳蚤缓存并打上 `CreatedBy = Player`；新建档案没有报价，因此是空操作。

补丁目标通过参数类型精确解析：

```text
SPTarkov.Server.Core.Servers.SaveServer
  RemoveProfile(MongoId) : bool
  DeleteProfileById(MongoId) : bool
  AddProfile(SptProfile) : void
```

### 幂等与回滚

- 注册时逐个检查 `DoesOfferExist`，已存在的报价直接跳过，不会触发 `RagfairOfferHolder.AddOffer` 的 ID 重生成逻辑，因此不会产生重复报价。
- 删除时按删除前抓取的报价 ID 清理，缺失的报价跳过；同时清理下架立即退还注册表里的对应项。
- 三个补丁任一注册失败（目标方法缺失等）不会影响其他补丁，回退为“重启后刷新缓存”的原生行为。

### 验证

1. 挂售若干物品，用 ProfileManager 删除该档案。
2. 立即搜索对应物品，确认报价已从跳蚤消失（不再需要重启）。
3. 上传一个带 `RagfairInfo.Offers` 的档案，确认其报价立即出现在跳蚤并可被购买/搜索。
4. 观察服务端日志：`Removed N cached flea offer(s) of profile ...` 与 `Registered N flea offer(s) for profile ...`。

## 1.6.0 新增：成交邮件显示真实买家昵称

### 背景与行为

SPT 4.0.13 在玩家报价成交时，原生 `GetLocalisedOfferSoldMessage` 会调用 `BotHelper.GetPmcNicknameOfMaxLength`，为 `{buyerNickname}` 随机生成 PMC 昵称。即使另一个真实档案通过跳蚤购买了报价，原生 `CompleteOffer` 也没有接收买方资料，所以卖家收到的 Ragman 邮件仍显示随机名字。

1.6.0 在真实玩家购买入口捕获买方 PMC 档案的 `Info.Nickname`，并且只在生成该次成交邮件的 `{buyerNickname}` 时使用：

```text
真实玩家 B 购买玩家 A 的报价
  -> TradeController.BuyPmcItemFromRagfair 捕获 B 的 PMC 昵称
  -> RagfairOfferHelper.CompleteOffer 给 A 结算
  -> GetLocalisedOfferSoldMessage 进入成交消息作用域
  -> BotHelper.GetPmcNicknameOfMaxLength 返回 B 的真实昵称
  -> A 收到显示 B 昵称的 Ragman 成交邮件
```

服务端模拟买家成交不经过 `TradeController.BuyPmcItemFromRagfair`，没有真实买家上下文，因此继续使用 SPT 原生随机 PMC 昵称。空白昵称也自动回退到原生随机昵称；昵称超过原生 `maxLength` 时按相同长度约束截断。

### 新增 Harmony 补丁

- `CaptureRealBuyerNicknamePatch`：Prefix/Finalizer 挂真实玩家购买入口，读取买方 `pmcData.Info.Nickname`，并确保正常或异常退出时都恢复之前的上下文。
- `ScopeOfferSoldMessagePatch`：Prefix/Finalizer 只标记原生成交消息格式化调用，防止真实昵称影响其他随机 PMC 名称用途。
- `UseRealBuyerNicknamePatch`：仅当以上两个上下文同时存在时跳过随机昵称生成并返回真实买家昵称，否则完整保留原方法。

补丁目标通过 SPT 4.0.13 程序集和参数类型精确解析：

```text
SPTarkov.Server.Core.Controllers.TradeController
  BuyPmcItemFromRagfair(MongoId, PmcData, RagfairOffer, OfferRequest, ItemEventRouterResponse) : void
SPTarkov.Server.Core.Helpers.RagfairOfferHelper
  GetLocalisedOfferSoldMessage(MongoId, int) : string
SPTarkov.Server.Core.Helpers.BotHelper
  GetPmcNicknameOfMaxLength(int, string) : string
```

上下文使用 `AsyncLocal` 隔离并发购买，并保存/恢复嵌套状态。若任一补丁无法注册，其他既有跳蚤修复仍会加载，成交邮件回退为 SPT 原生随机昵称。

### 验证

1. 启动两个不同昵称的档案 A（卖家）和 B（买家）。
2. A 在跳蚤挂售物品，B 搜索并购买该玩家报价。
3. 回到 A，确认 Ragman 成交邮件中的买家昵称等于 B 的 PMC 昵称。
4. 等待一次服务器模拟成交，确认此类邮件仍显示随机 PMC 昵称。

## 与 ProfileManager 插件的兼容性

### 结论

不冲突，且 1.5.0 起两者是配合关系：ProfileManager 负责删除/上传档案，RagfairFix 挂在其调用的 `SaveServer` 方法上同步跳蚤报价缓存。

### 核对依据

- Harmony 补丁面零交集：ProfileManager 插件不引用 Harmony、没有任何补丁；RagfairFix 的补丁目标（`ReturnUnsoldPlayerOffer`、`FlagOfferForRemoval`、`EnoughExpiredOffersExistToProcess`、`SaveServer.RemoveProfile/DeleteProfileById/AddProfile`、`BuyPmcItemFromRagfair`、`GetLocalisedOfferSoldMessage`、`GetPmcNicknameOfMaxLength`）不会与它重复挂载。
- 路由独立：ProfileManager 通过 `IHttpListener` 只接管 `/profileManager/*` 前缀；RagfairFix 不注册 HTTP 路由。
- DI 与加载独立：两者都是独立程序集、各自 `[Injectable]` + `IOnLoad`，TypePriority 不同（ProfileManager `PreSptModLoader + 1`，RagfairFix `SaveCallbacks + 1`），无循环依赖。
- 元数据无冲突：ModGuid/作者不同（`com.Mochix2Neko.ProfileManager` vs `com.ch46284.ragfair-fix`），均未声明 `Incompatibilities` 或 `ModDependencies`。

### 配合关系

| ProfileManager 操作 | 调用的 SaveServer 方法 | RagfairFix 1.5.0 钩子 |
|---|---|---|
| 删除档案 | `RemoveProfile` | `RemoveProfileOfferCleanupPatch`：立即清缓存报价 |
| 上传档案（先删旧） | `DeleteProfileById` | `DeleteProfileByIdOfferCleanupPatch`：清旧报价 |
| 上传档案（再添新） | `AddProfile` | `AddProfileOfferRegisterPatch`：立即注册新报价 |

### 注意事项

- 钩子挂在 `SaveServer` 层，覆盖面比 ProfileManager 更广：启动器删除档案（`LauncherCallbacks` / `LauncherV2Controller`）同样会触发清缓存，语义一致，无害。
- 上传带已过期报价的档案：注册后会被下一次跳蚤更新标记过期并走 Ragman 退还（配合 1.4.0 的退还路径），属预期行为。
- 未来风险：若 ProfileManager 以后改用 Harmony 挂 `SaveServer` 的同一方法，才需要关注补丁执行顺序；目前不存在。

## 为什么手动下架不是立即退还

SPT 4.0.13 的原生流程不是同步退还：

```text
手动下架
  -> FlagOfferForRemoval 把 EndTime 缩短为 now + Sell.ExpireSeconds
  -> 等待 RagfairServer 定时 Update
  -> 标记已过期报价
  -> 达到批处理阈值后调用 ReturnUnsoldPlayerOffer
  -> Ragman 邮件退还
```

1.4.0 之后，手动下架的报价不再受批处理阈值限制（见上文），但 `Sell.ExpireSeconds` 等待期仍然保留。

## SVM 的直接影响

当前 SVM 活动预设 `Presets/1.json` 包含：

```json
"DynamicOffers": {
  "ExpireThreshold": 60
}
```

对 SVM 2.1.2 DLL 的 IL 检查确认它执行：

```csharp
ragfairConfig.Dynamic.ExpiredOfferThreshold = svmPreset.DynamicOffers.ExpireThreshold;
```

SPT 4.0.13 仅在以下条件成立时处理整批过期报价：

```csharp
ragfairOfferHolder.GetExpiredOfferCount()
    >= ragfairConfig.Dynamic.ExpiredOfferThreshold
```

1.4.0 的手动下架立即退还不受此门槛影响：`ExpiredOfferThresholdBypassPatch` 会在存在已到期的下架报价时直接放行。因此 SVM 的 `ExpireThreshold` 保持 60 只影响自然过期报价的批处理节奏。若只想观察自然过期路径，可临时改为 `1` 并重启服务端；不建议设为 `0`，否则每次跳蚤更新都可能进入清理和强制 GC 流程。

SVM 的 `Sell_mult = 0.01` 写入 `Sell.Chance.SellMultiplier`，影响模拟买家购买概率，不控制手动下架退还时间。

## 诊断版本说明

RagfairFix 1.3.0 曾加入以下标签用于定位运行时流程：

- `RF_RETURN_BEGIN`
- `RF_RETURN_END`
- `RF_RETURN_EXCEPTION`
- `RF_RETURN_ORPHAN_SKIPPED`
- `RF_CLEANUP_*`

这些日志不改变退还逻辑，但会为每次退还输出详细报价快照。目前已恢复 1.2.0，以上逐次诊断日志不再产生。若以后重新启用诊断，应只临时加载 1.3.0，复现后再回退。

## 文件与回滚

- 活动 DLL：`mods/MilkRagfairFix/RagfairFix.dll`（1.6.0 构建后替换）
- 稳定备份：`mods/MilkRagfairFix/RagfairFix.dll.1.2.0.bak`
- 诊断版本：`mods/MilkRagfairFix/RagfairFix.dll.1.3.0`
- 更早的禁用版本：`mods/MilkRagfairFix/RagfairFix.dll.Disabled`
- 源码：`ragfairfix_src/`

SPT 只应加载扩展名恰好为 `.dll` 的活动文件。旁路备份不要改回 `.dll`，除非明确执行版本切换。1.6.0 源码在 `ragfairfix_src/`，构建命令：

```text
dotnet build RagfairFix.csproj -c Release
```

输出布局为 `bin/Release/net9.0/user/mods/RagfairFix/RagfairFix.dll`。

## 后续验证步骤

### A. 手动下架立即退还（1.4.0）

1. 保持 SVM `ExpireThreshold` 为当前值（60），无需改动。
2. 挂售一个可识别物品，再手动下架。
3. 等待 `Sell.ExpireSeconds`（默认 71 秒）到期后的下一次跳蚤更新（默认约 8 秒）。
4. 确认 Ragman 收到退还邮件，物品数量正确，报价不再出现在跳蚤。
5. 若未退还，检查服务端是否出现 `Failed to register delisted flea offer` 或既有 `Skipped orphaned flea offer` / `Failed to validate flea offer` 告警。

### B. 自然过期路径（可选）

1. 将 SVM `ExpireThreshold` 临时调整为 `1`，重启服务端。
2. 挂售一个可识别物品，不做任何操作等其自然过期。
3. 确认 Ragman 退还邮件与数量正确。
4. 只有在该路径仍异常时，才临时启用 1.3.0 诊断版本。

### C. 删除/上传后报价缓存同步（1.5.0）

1. 挂售若干物品，用 ProfileManager 删除该档案，确认报价立即从跳蚤消失（无需重启）。
2. 上传一个带 `RagfairInfo.Offers` 的档案，确认其报价立即出现在跳蚤并可被购买/搜索（无需重启）。
3. 检查服务端日志中的 `Removed N cached flea offer(s) of profile ...` 与 `Registered N flea offer(s) for profile ...`。
4. 若没有上述日志且报价仍残留/未注册，检查服务端是否出现 `Failed to enable flea offer cache sync ...` 告警。

## 未实现的行为

- 没有把手动下架改成点击瞬间同步退还。
- 没有绕过 SPT 的 `Sell.ExpireSeconds`。
- 没有删除无法确认归属的孤儿物品或报价。
