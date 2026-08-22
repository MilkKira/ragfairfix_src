# RagfairFix 排查与维护交接

## 当前状态

- 目标环境：SPT 4.0.13，.NET 9。
- 当前稳定版本：RagfairFix 1.4.0。
- 作者与 Mod GUID：`Mochix2Milk` / `com.ch46284.ragfair-fix`。
- 1.3.0 的逐次退还诊断日志已经从源码移除；已安装版本恢复为经过校验的 1.2.0 备份。
- 1.3.0 DLL 被保留为旁路文件 `RagfairFix.dll.1.3.0`，不会被 SPT 当作插件加载。
- 1.4.0 新增“手动下架后等 `Sell.ExpireSeconds` 到期即立即退还”的独立 Harmony 补丁（见下）。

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

- 活动 DLL：`mods/MilkRagfairFix/RagfairFix.dll`（1.4.0 构建后替换）
- 稳定备份：`mods/MilkRagfairFix/RagfairFix.dll.1.2.0.bak`
- 诊断版本：`mods/MilkRagfairFix/RagfairFix.dll.1.3.0`
- 更早的禁用版本：`mods/MilkRagfairFix/RagfairFix.dll.Disabled`
- 源码：`ragfairfix_src/`

SPT 只应加载扩展名恰好为 `.dll` 的活动文件。旁路备份不要改回 `.dll`，除非明确执行版本切换。1.4.0 源码在 `ragfairfix_src/`，构建命令：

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

## 未实现的行为

- 没有把手动下架改成点击瞬间同步退还。
- 没有绕过 SPT 的 `Sell.ExpireSeconds`。
- 没有删除无法确认归属的孤儿物品或报价。
