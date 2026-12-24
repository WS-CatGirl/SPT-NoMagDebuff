# No Magazine Debuff（服务端 mod，SPT 5.0.0）

[English](README.en.md) | **简体中文**

一个**纯服务端**的 SPT 模组：按配置去掉弹匣的负面修正，支持三种用法——**去压弹 Debuff**、**去负人机工效**（仅弹匣，其他配件不动）、**全量去除版**（压弹 Debuff + 弹匣负人机工效）。

> ⚠️ **设计目的：这是一个「改善手感 / 平衡调整」的模组，不是修复 bug。**
> 原版里部分大容量弹匣（弹鼓、四排弹匣等）附带正的装填/检查时间修正和负的人机工效，作为容量与人机工效的代价。本模组**故意**把这类负面修正清零，同时**保留**所有负值加速 buff、正值人机工效加成与其它属性（`MalfunctionChance` 故障率等）。三种用法只靠 `config.json` 的开关组合切换，不需要安装多个版本，也不要把它当成故障来排查。

---

## 这个模组做什么

启动时改写物品模板内存表中的字段，只处理弹匣，且只按对应开关把「负面」值清零：

| 属性 | 含义 | 处理 |
| --- | --- | --- |
| `LoadUnloadModifier` | 装弹 / 卸弹耗时修正，正数 = 变慢 | 当 `clearLoadUnloadModifier=true` 时，`> 0` 改为 `0` |
| `CheckTimeModifier` | 检查弹匣耗时修正，正数 = 变慢 | 当 `clearCheckTimeModifier=true` 时，`> 0` 改为 `0` |
| `Ergonomics`（弹匣） | 弹匣人机工效修正 | 当 `clearNegativeErgonomics=true` 时，仅弹匣的 `< 0` 改为 `0` |
| `Ergonomics`（正值） | 弹匣正人机工效加成（最高 `+5`） | ❌ 保留 |
| **负值修正**（`LoadUnloadModifier` / `CheckTimeModifier`） | 加速类正面 buff（如检查速度 `-35`、`-50`） | ❌ 保留 |
| `MalfunctionChance`、`CheckOverride`、容量、弹药类型等 | 其它弹匣属性 | ❌ 不动 |
| 非弹匣物品 | 武器、枪口、消音器、瞄具、握把、弹药等 | ❌ 永远不动 |

判定方式：沿 `TemplateItem.Parent` 祖先链上溯，命中 `Magazine`（`5448bc234bdc2d3c308b4569`）或 `CylinderMagazine`（`610720f290b75a49ff2e5e25`）即算弹匣，包括 mod 添加的克隆模板，不依赖名字。因此**即使开启 `clearNegativeErgonomics`，也只影响弹匣**，非弹匣配件上的负人机工效全部保持原样。

SPT 5.0.0 数据实测（`items.json`）：

- 235 个具体弹匣：`Ergonomics < 0` 共 **182** 个（最低 `-30`），`== 0` 10 个，`> 0` 43 个（最高 `+5`）
- 带正 `LoadUnloadModifier` / `CheckTimeModifier` 的弹匣共 52 个，且全部包含在那 182 个负人机工效弹匣中
- 非弹匣物品中有 **836** 个带负人机工效（枪口、消音器、瞄具等），**一个都不会被碰到**
- 全量去除版命中的弹匣为 **182** 个（去重后；其中 52 个同时清掉装填/检查时间正值）

所有改动都在服务端内存里，**不写** `items.json`，重启服务端即恢复原样。

## 三种用法（`config.json` 开关组合）

| 用法 | `clearLoadUnloadModifier` | `clearCheckTimeModifier` | `clearNegativeErgonomics` |
| --- | --- | --- | --- |
| 去压弹 Debuff（仓库自带默认配置） | `true` | `true` | `false` |
| 去负人机工效（仅弹匣） | `false` | `false` | `true` |
| 全量去除版（压弹 Debuff + 弹匣负人机工效） | `true` | `true` | `true` |

- 「全量去除版」= 压弹/检查时间 Debuff + 弹匣负人机工效，**不含** `MalfunctionChance` 等其它属性。
- 也可以自由组合这三个开关。改完 `config.json` 后**重启服务端**，客户端再重新登录一次。
- 示例（全量去除版）：

  ```json
  {
    "enabled": true,
    "dryRun": false,
    "clearLoadUnloadModifier": true,
    "clearCheckTimeModifier": true,
    "clearNegativeErgonomics": true,
    "writeReport": true,
    "reportFile": "report.json"
  }
  ```

## 纯服务端，客户端不需要装任何东西

| 证据 | 说明 |
| --- | --- |
| 目标框架 `net10.0` | SPT 服务端插件框架（客户端是 Unity/IL2CPP，不走 .NET 10） |
| 只引用 `SPTarkov.Server.Core` / `SPTarkov.DI` / `SPTarkov.Common` | 全是服务端程序集 |

服务端在 `PostLoad` 阶段把模板表内存改好，客户端登录时通过 `/client/items` 拉到的就是这份数据（包括 `Ergonomics`）。同一服务器的所有玩家一起生效。**原版 SPT 客户端即可，不需要任何客户端插件。**

## 安装

1. 把构建产物（或源码构建输出）整体放到：

   ```text
   <SPT根目录>\SPT_Runtime\user\mods\NoMagDebuff\
   ```

   目录里至少需要：`NoMagDebuff.dll`、`config.json`。`package.json` 可一并放入（人类可读元数据，SPT 5.0.0 不读取它）。

2. 如果是全新安装的 SPT 5.0，`SPT_Runtime\user\` 可能还没生成：服务端首次启动会自动创建 `user\mods\`，也可以手动创建 `SPT_Runtime\user\mods\NoMagDebuff\` 后再放入文件。

3. 重启 SPT 服务端。**必须重启服务端**——模组只在服务端启动时执行。

4. 客户端重新登录一次（重建模板缓存），改动即生效。

> 只有 `NoMagDebuff.dll` 会被加载：SPT 会把 mod 目录下**所有** dll 当 mod 加载，别把依赖 dll 丢进去。

## 使用

### 生效时机

- 服务端启动时跑一次补丁（`OnLoad`，`OnLoadOrder.PostLoad`，即所有 mod 注入完之后）
- 之后前 10 次更新（`IOnUpdate`）里再复查几遍，防止别的 mod 在 `PostLoad` 之后才注入或改写模板；复查时发现新的符合开关条件的值会再次清零并写日志
- 客户端需要重新登录才会拿到新模板；服务端重启即可完全恢复

### 配置文件 `config.json`

| 字段 | 默认 | 作用 |
| --- | --- | --- |
| `enabled` | `true` | 总开关，`false` 时模组完全不动作（改完要**重启服务端**） |
| `dryRun` | `false` | 演练模式：只统计、不改模板，报告写成 `dry-report.json`，用来先看会命中多少 |
| `clearLoadUnloadModifier` | `true` | 清零正的 `LoadUnloadModifier`（装弹/卸弹变慢） |
| `clearCheckTimeModifier` | `true` | 清零正的 `CheckTimeModifier`（检查弹匣变慢） |
| `clearNegativeErgonomics` | `false` | 清零弹匣的负 `Ergonomics`（`< 0` 改为 `0`；正值与非弹匣配件不动） |
| `writeReport` | `true` | 是否写 `report.json` |
| `reportFile` | `"report.json"` | 报告文件名 |

> `config.json` 里没出现的键按代码默认值处理。
> 如果配置文件丢失，模组会自动写出一份默认 `config.json`（默认对应「去压弹 Debuff」用法，`clearNegativeErgonomics=false`）。想用另外两种用法，把上表里对应开关改好即可。
> 不确定时先把 `dryRun` 设为 `true` 跑一次，看报告里的命中数，再改成 `false`。

### 启动日志怎么读

默认配置（去压弹 Debuff）的日志示例：

```text
[NoMagDebuff] pass 'OnLoad': scanned=5902 magazines=235 patched=52 (load=49 check=46 ergo=0) remainingPositive=(load=0 check=0) remainingNegativeErgo=182 preservedPositiveErgo=43 preservedNegative=(load=66 check=79) dryRun=False
```

全量去除版的日志示例：

```text
[NoMagDebuff] pass 'OnLoad': scanned=5902 magazines=235 patched=182 (load=49 check=46 ergo=182) remainingPositive=(load=0 check=0) remainingNegativeErgo=0 preservedPositiveErgo=43 preservedNegative=(load=66 check=79) dryRun=False
```

| 字段 | 含义 |
| --- | --- |
| `scanned` | 扫过的具体物品模板数（不含抽象 Node 节点） |
| `magazines` | 判定为弹匣的具体模板数（不含抽象基类节点） |
| `patched` | 本轮新清零的模板数（一个弹匣多项命中只算一次） |
| `load` | 其中因 `LoadUnloadModifier > 0` 被清零的模板数 |
| `check` | 其中因 `CheckTimeModifier > 0` 被清零的模板数 |
| `ergo` | 其中因 `Ergonomics < 0` 被清零的弹匣模板数（开关关闭时为 `0`） |
| `remainingPositive` | 本轮结束后仍带正数装填/检查修正的弹匣数（开启对应开关时正常应为 `0 / 0`） |
| `remainingNegativeErgo` | 本轮结束后仍带负人机工效的弹匣数（开启 `clearNegativeErgonomics` 后应为 `0`） |
| `preservedPositiveErgo` | 保留正人机工效的弹匣数（原版数据为 43） |
| `preservedNegative` | 保留负值（装填/检查加速 buff）的弹匣数 |
| `dryRun` | 是否为演练模式 |

一个弹匣的 `load`、`check`、`ergo` 可能同时命中，所以三者相加可以大于 `patched`。

### `report.json`

每次启动写入，并在前 10 个复查 tick 发现新改动时更新：命中数量汇总，以及 `changed` 列表——每个被改动弹匣的模板 id、内部名、短名，和改动前后的 `loadBefore` / `loadAfter` / `checkBefore` / `checkAfter` / `ergoBefore` / `ergoAfter`。

新增/相关汇总字段：

- `changedLoadUnload`、`changedCheckTime`、`changedNegativeErgonomics`
- `remainingPositiveLoadUnload`、`remainingPositiveCheckTime`、`remainingNegativeErgonomics`
- `preservedPositiveErgonomics`、`preservedNegativeLoadUnload`、`preservedNegativeCheckTime`

排查「某个弹匣怎么还是慢」时先看这里。

## 关闭 / 卸载

- 临时关闭：`config.json` 的 `enabled` 改成 `false`，重启服务端
- 只关装填修正：`clearLoadUnloadModifier` 改 `false`
- 只关检查修正：`clearCheckTimeModifier` 改 `false`
- 关闭弹匣负人机工效清理：`clearNegativeErgonomics` 改 `false`
- 完全卸载：删掉 `user\mods\NoMagDebuff\` 整个目录，重启服务端（模板恢复原版）

## 从源码使用（不提供 Release 二进制包）

**本仓库不提供 Release / 二进制包，也不把构建产物入库；版本以 Git Tag 标记（当前源码版本 `0.3.0`；历史 Tag：`v0.2.0`、`v0.1.0`）。** 想用就直接拿源码，自己构建：

```bash
git clone https://github.com/WS-CatGirl/SPT-NoMagDebuff.git
cd SPT-NoMagDebuff

# 默认在仓库同级目录找 SPT_Runtime；也可以显式指定
dotnet build -c Release -p:SptDir="E:\Escape From Takov\SPT_Runtime"
```

产物在 `bin\Release\`：`NoMagDebuff.dll` + `config.json` + `package.json` + `README.md` + `README.en.md` + `LICENSE`，整个目录放进 `SPT_Runtime\user\mods\NoMagDebuff\` 即可。

需要 .NET 10 SDK（`TargetFramework=net10.0`）。

为什么不做 Release：这个模组的全部行为都由 `config.json` 决定，源码就是唯一的「发布物」；直接构建能保证与你当前的 SPT 版本对齐，也不会有二进制和源码版本对不上的问题。

## 工作原理（简要）

- 入口：`[Injectable(InjectionType.Singleton, OnLoadOrder.PostLoad)]` + `IOnLoad.OnLoadAsync`，在所有 mod 注入完之后执行
- 模板表：注入 `TemplateTable`，`Items` 是 `Dictionary<MongoId, TemplateItem>`；`/client/items` 每次请求实时序列化内存表，所以改内存不需要重建缓存
- 弹匣判定：沿 `TemplateItem.Parent` 祖先链上溯，命中 `Magazine`（`5448bc234bdc2d3c308b4569`）或 `CylinderMagazine`（`610720f290b75a49ff2e5e25`）即算弹匣，跳过这两个抽象基类节点本身，与本地化名字无关
- 修正清零：按开关分别处理
  - `ClearLoadUnloadModifier && LoadUnloadModifier > 0` → 置 `0`
  - `ClearCheckTimeModifier && CheckTimeModifier > 0` → 置 `0`
  - `ClearNegativeErgonomics && Ergonomics < 0` → 置 `0`（仅弹匣；正值与 `null` 保持不变）
- 复查：`IOnUpdate` 前 10 个 tick 重新扫描，防止其它模组在之后改写模板
- 模组元数据：`NoMagDebuffMetadata : IModMetadata` 硬编码在 C# 里（SPT 5.0.0 不读取 `package.json` 做加载）

## 兼容性

- SPT 5.0.x（按 5.0.0 服务端程序集编译验证，对应游戏 1.3.5.1）；4.1.x 及更早版本不再声明支持，旧版请使用对应历史版本（`v0.2.0` 及以前）
- 5.0 客户端为 IL2CPP 且元数据已加密，本模组只改写服务端模板字段；客户端压弹/检查/人机工效的实际逻辑无法静态核验，需进游戏实测确认（服务端数据中的字段名与含义与 4.1.6 保持一致）
- 若其它 mod 通过补丁直接修改客户端/服务端的弹匣装填、检查或人机工效逻辑（而不是模板字段），本模组不会与之对抗；本模组只处理模板里的三个修正字段
- 若其它 mod 在 `PostLoad` 之后才注入模板，本模组会在前 10 个更新 tick 内复查并处理
- 与本模组同时修改弹匣模板的 mod 同时启用时，以最后写入的值为准；排查时看各自日志与 `report.json`

## 常见问题

**Q：会不会把我原本就加速的弹匣改慢？**
A：不会。装填/检查只清零正数，负值（加速 buff）原样保留；人机工效只清零弹匣的负值，正值加成原样保留。日志里的 `preservedNegative` 与 `preservedPositiveErgo` 就是保留的数量。

**Q：开启 `clearNegativeErgonomics` 后会不会动到枪口、消音器、瞄具的负人机工效？**
A：不会。主循环先做弹匣祖先链判定，非弹匣模板直接跳过。SPT 5.0.0 中那 836 个带负人机工效的非弹匣物品不会被改动。

**Q：为什么改了 `config.json` 没反应？**
A：改完必须**重启服务端**；客户端若已登录，还需要重新登录一次才会重新拉 `/client/items`。

**Q：会不会影响我原来的 `items.json`？**
A：不会。全部改动在服务端内存，`items.json` 文件不会被写。删掉模组重启即恢复。

**Q：为什么有的弹匣改完后还是比别的慢？**
A：取决于你用哪种用法。如果没开 `clearNegativeErgonomics`，剩下的差异可能来自 `Ergonomics`；如果开了全量版，则可能来自 `CheckOverride`、容量、换弹动画等本模组不碰的属性。可以在 `report.json` 里核对具体弹匣的 `loadBefore` / `checkBefore` / `ergoBefore`。

**Q：支持 Scav 的武器、mod 添加的弹匣吗？**
A：支持。判定只看模板祖先链；只要新弹匣继承自 `Magazine` / `CylinderMagazine`，就会被处理，与是不是原版、是不是 Scav 无关。

## 许可证

MIT，见 `LICENSE`。

## 开源信息

- 仓库里没有任何密钥、`.env`、日志或构建产物；`bin/`、`obj/`、`report.json`、`dry-report.json` 由 `.gitignore` 过滤
- 仓库地址：https://github.com/WS-CatGirl/SPT-NoMagDebuff
- 作者：WS-CatGirl（路边一只萝莉控芙芙） <whitesocks_crs@outlook.com>
- 当前版本：`0.3.0`，适配 SPT `~5.0.0`（针对 5.0.0 服务端构建，对应游戏 1.3.5.1）
