# No Magazine Debuff（服务端 mod，SPT 4.1.6）

[English](README.en.md) | **简体中文**

一个**纯服务端**的 SPT 模组：去掉所有弹匣的**装填 / 检查速度负面修正**，让弹鼓、大弹匣这些带「压子弹变慢」debuff 的弹匣不再拖慢你的手速。

> ⚠️ **设计目的：这是一个「改善手感 / 平衡调整」的模组，不是修复 bug。**
> 原版里部分大容量弹匣（弹鼓、四排弹匣等）附带正的装填/检查时间修正，作为容量与人机工效的代价。本模组**故意**把这类负面修正清零，同时**保留**所有负值（加速类正面 buff）与其它属性（人机工效、故障率等）。如果你只想关掉其中一项，去 `config.json` 改对应开关即可，而不要把它当成故障来排查。

---

## 这个模组做什么

启动时改写物品模板内存表中的 `LoadUnloadModifier` 与 `CheckTimeModifier` 字段，只把**正数**清零：

| 属性 | 含义 | 处理 |
| --- | --- | --- |
| `LoadUnloadModifier` | 装弹 / 卸弹耗时修正，正数 = 变慢 | ✅ `> 0` 改为 `0` |
| `CheckTimeModifier` | 检查弹匣耗时修正，正数 = 变慢 | ✅ `> 0` 改为 `0` |
| **负值修正** | 加速类正面 buff（如检查速度 `-35`、`-50`） | ❌ 保留 |
| `Ergonomics` | 人机工效修正（`-30` ~ `+7`） | ❌ 不动 |
| `MalfunctionChance` | 故障率修正 | ❌ 不动 |
| `CheckOverride`、容量、弹药类型等 | 其它弹匣属性 | ❌ 不动 |
| 非弹匣物品 | 武器、配件、弹药等 | ❌ 不动 |

判定方式：沿 `TemplateItem.Parent` 祖先链上溯，命中 `Magazine`（`5448bc234bdc2d3c308b4569`）或 `CylinderMagazine`（`610720f290b75a49ff2e5e25`）即算弹匣，包括 mod 添加的克隆模板，不依赖名字。

只改这两个字段，**不写** `items.json`，不碰其它属性；所有改动都在服务端内存里，重启服务端即恢复原样。

## 纯服务端，客户端不需要装任何东西

| 证据 | 说明 |
| --- | --- |
| 目标框架 `net10.0` | SPT 服务端插件框架（客户端是 Unity/IL2CPP，不走 .NET 10） |
| 只引用 `SPTarkov.Server.Core` / `SPTarkov.DI` / `SPTarkov.Common` | 全是服务端程序集 |

服务端在 `PostLoad` 阶段把模板表内存改好，客户端登录时通过 `/client/items` 拉到的就是这份数据。同一服务器的所有玩家一起生效。**原版 SPT 客户端即可，不需要任何客户端插件。**

## 安装

1. 把构建产物（或源码构建输出）整体放到：

   ```text
   <SPT根目录>\SPT_Runtime\user\mods\NoMagDebuff\
   ```

   目录里至少需要：`NoMagDebuff.dll`、`config.json`。`package.json` 可一并放入（人类可读元数据，SPT 4.1.6 不读取它）。

2. 重启 SPT 服务端。**必须重启服务端**——模组只在服务端启动时执行。

3. 客户端重新登录一次（重建模板缓存），改动即生效。

> 只有 `NoMagDebuff.dll` 会被加载：SPT 会把 mod 目录下**所有** dll 当 mod 加载，别把依赖 dll 丢进去。

## 使用

### 生效时机

- 服务端启动时跑一次补丁（`OnLoad`，`OnLoadOrder.PostLoad`，即所有 mod 注入完之后）
- 之后前 10 次更新（`IOnUpdate`）里再复查几遍，防止别的 mod 在 `PostLoad` 之后才注入或改写模板；复查时发现新的正数修正会再次清零并写日志
- 客户端需要重新登录才会拿到新模板；服务端重启即可完全恢复

### 配置文件 `config.json`

| 字段 | 默认 | 作用 |
| --- | --- | --- |
| `enabled` | `true` | 总开关，`false` 时模组完全不动作（改完要**重启服务端**） |
| `dryRun` | `false` | 演练模式：只统计、不改模板，报告写成 `dry-report.json`，用来先看会命中多少 |
| `clearLoadUnloadModifier` | `true` | 清零正的 `LoadUnloadModifier`（装弹/卸弹变慢） |
| `clearCheckTimeModifier` | `true` | 清零正的 `CheckTimeModifier`（检查弹匣变慢） |
| `writeReport` | `true` | 是否写 `report.json` |
| `reportFile` | `"report.json"` | 报告文件名 |

> `config.json` 里没出现的键按代码默认值处理。
> 如果配置文件丢失，模组会自动写出一份默认 `config.json`。

最省事的安全起见：不确定时先把 `dryRun` 设为 `true` 跑一次，看 `report.json` 的命中数，再改成 `false`。

### 启动日志怎么读

服务端控制台会打印一行统计：

```text
[NoMagDebuff] pass 'OnLoad': scanned=5655 magazines=224 patched=39 (load=31 check=34) remainingPositive=(load=0 check=0) preservedNegative=(load=64 check=46) dryRun=False
```

| 字段 | 含义 |
| --- | --- |
| `scanned` | 扫过的物品模板总数 |
| `magazines` | 判定为弹匣的具体模板数（不含抽象基类节点） |
| `patched` | 本轮新清零的模板数 |
| `load` | 其中因 `LoadUnloadModifier > 0` 被清零的模板数 |
| `check` | 其中因 `CheckTimeModifier > 0` 被清零的模板数 |
| `remainingPositive` | 本轮结束后仍带正数修正的弹匣数（正常应为 `0 / 0`） |
| `preservedNegative` | 保留负值（加速 buff）的弹匣数 |
| `dryRun` | 是否为演练模式 |

一个弹匣的 `load` 与 `check` 可能同时命中，所以 `load + check` 可以大于 `patched`。

### `report.json`

每次启动覆盖写入一次：命中数量汇总，以及 `changed` 列表——每个被改动的弹匣的模板 id、内部名、短名，和改动前后的 `loadBefore` / `loadAfter` / `checkBefore` / `checkAfter`。排查「某个弹匣怎么还是慢」时先看这里。

## 关闭 / 卸载

- 临时关闭：`config.json` 的 `enabled` 改成 `false`，重启服务端
- 只关装填修正：`clearLoadUnloadModifier` 改 `false`
- 只关检查修正：`clearCheckTimeModifier` 改 `false`
- 完全卸载：删掉 `user\mods\NoMagDebuff\` 整个目录，重启服务端（模板恢复原版）

## 从源码使用（不发 Tag / Release）

**本仓库不发布 Git Tag，也不提供任何 Release / 二进制包。** 想用就直接拿源码，自己构建：

```bash
git clone https://github.com/WS-CatGirl/SPT-NoMagDebuff.git
cd SPT-NoMagDebuff

# 默认在仓库同级目录找 SPT_Runtime；也可以显式指定
dotnet build -c Release -p:SptDir="D:\SPT\SPT_Runtime"
```

产物在 `bin\Release\`：`NoMagDebuff.dll` + `config.json` + `package.json` + `README.md`，整个目录放进 `SPT_Runtime\user\mods\` 即可。

需要 .NET 10 SDK（`TargetFramework=net10.0`）。

为什么不做 Release：这个模组的全部行为都由 `config.json` 决定，源码就是唯一的「发布物」；直接构建能保证与你当前的 SPT 版本对齐，也不会有二进制和源码版本对不上的问题。

## 工作原理（简要）

- 入口：`[Injectable(InjectionType.Singleton, OnLoadOrder.PostLoad)]` + `IOnLoad.OnLoadAsync`，在所有 mod 注入完之后执行
- 模板表：注入 `TemplateTable`，`Items` 是 `Dictionary<MongoId, TemplateItem>`；`/client/items` 每次请求实时序列化内存表，所以改内存不需要重建缓存
- 弹匣判定：沿 `TemplateItem.Parent` 祖先链上溯，命中 `Magazine`（`5448bc234bdc2d3c308b4569`）或 `CylinderMagazine`（`610720f290b75a49ff2e5e25`）即算弹匣，跳过这两个抽象基类节点本身，与本地化名字无关
- 修正清零：仅当 `Properties.LoadUnloadModifier > 0` 或 `Properties.CheckTimeModifier > 0` 时置为 `0`；负数与 `null` 保持不变
- 复查：`IOnUpdate` 前 10 个 tick 重新扫描，防止其它模组在之后改写模板
- 模组元数据：`NoMagDebuffMetadata : IModMetadata` 硬编码在 C# 里（SPT 4.1.6 不读取 `package.json` 做加载）

## 兼容性

- SPT 4.1.x（开发与验证版本 4.1.6，游戏 0.16.9.5）
- 若其它 mod 通过补丁直接修改客户端/服务端的弹匣装填、检查逻辑（而不是模板字段），本模组不会与之对抗；本模组只处理模板里的两个修正字段
- 若其它 mod 在 `PostLoad` 之后才注入模板，本模组会在前 10 个更新 tick 内复查并清零
- 与本模组同时修改弹匣模板的 mod 同时启用时，以最后写入的值为准；排查时看各自日志与 `report.json`

## 常见问题

**Q：会不会把我原本就加速的弹匣改慢？**
A：不会。只清零正数，负值（加速 buff）原样保留，日志里的 `preservedNegative` 就是保留的数量。

**Q：为什么改了 `config.json` 没反应？**
A：改完必须**重启服务端**；客户端若已登录，还需要重新登录一次才会重新拉 `/client/items`。

**Q：会不会影响我原来的 `items.json`？**
A：不会。全部改动在服务端内存，`items.json` 文件不会被写。删掉模组重启即恢复。

**Q：为什么有的弹匣改完后还是比别的慢？**
A：剩下的是 `Ergonomics`、`CheckOverride`、容量、换弹动画等其它属性，本模组按设计不碰它们。可以在 `report.json` 里核对具体弹匣的 `loadBefore` / `checkBefore`。

**Q：支持 Scav 的武器、mod 添加的弹匣吗？**
A：支持。判定只看模板祖先链；只要新弹匣继承自 `Magazine` / `CylinderMagazine`，就会被处理，与是不是原版、是不是 Scav 无关。

## 许可证

MIT，见 `LICENSE`。

## 开源信息

- 仓库里没有任何密钥、`.env`、日志或构建产物；`bin/`、`obj/`、`report.json`、`dry-report.json` 由 `.gitignore` 过滤
- 仓库地址：https://github.com/WS-CatGirl/SPT-NoMagDebuff
- 作者：白丝小猫娘 <whitesocks_crs@outlook.com>
- 当前版本：`0.1.0`，适配 SPT `~4.1.0`（开发与验证版本 4.1.6，游戏 0.16.9.5）
