# Justachae 2.0.0

独立商人 Justachae，用于 **SPT 5.0.0**。这是一个模组：商人和他卖的所有物品（ENVG-B、F-PANO、ECOTI、RAILINK，以及夹式瞄具 AN/PVS-27、AN/PVS-30、UTC XII）都在里面。SPT 4.1.x 请用 [1.0.0](https://github.com/UstAchae/K-Justachae/releases/tag/v1.0.0)，两个版本不能混用。

The trader Justachae for **SPT 5.0.0**. One mod: the trader and every item he sells (ENVG-B, F-PANO, ECOTI, RAILINK and the clip-on sights AN/PVS-27, AN/PVS-30, UTC XII). For SPT 4.1.x use [1.0.0](https://github.com/UstAchae/K-Justachae/releases/tag/v1.0.0); the two cannot be mixed.

## 安装 / Install

关掉游戏和服务端，把压缩包里的 `BepInEx` 和 `SPT_Runtime` 两个文件夹解压到游戏根目录（和 `EscapeFromTarkov.exe` 同一层）。装好后是这两个文件夹，缺一不可：

- `SPT_Runtime/user/mods/Justachae`（服务端）
- `BepInEx/plugins/Justachae`（客户端）

Close the game and the server, then extract the `BepInEx` and `SPT_Runtime` folders into the game folder (next to `EscapeFromTarkov.exe`). You get `SPT_Runtime/user/mods/Justachae` (server) and `BepInEx/plugins/Justachae` (client); both are needed.

游戏里按 F12，所有设置都在一个“Justachae”条目下面。设置的文字跟随游戏语言：游戏是中文时显示中文，其他语言显示英文。

In the F12 window all settings stand under one entry, "Justachae". They are shown in English unless the game is set to Chinese.

## 和夜视仪模组一起用 / With the night-vision mods

ENVG-B、F-PANO 和 ECOTI 不需要别的模组也能用，这时画面盖在整个屏幕上。装了下面任意一个模组和它对应的 addon，画面就显示在夜视仪的目镜里；两个都装时，用 K-3PS-C 的总开关选用哪一个：

The ENVG-B, F-PANO and ECOTI work without any other mod; their picture is then laid over the whole screen. With either of these mods and the addon for it installed it is shown inside the goggles' eyepieces; with both, K-3PS-C's master switch picks which one is used:

- [K-3PS-C 3.1.0](https://github.com/UstAchae/K-3PS-C/releases/tag/v3.1.0) + `Justachae-Addon-K-3PS-C-1.0.0.zip`
- [K-3PS-C's NVGs for Vanilla 1.1.0](https://github.com/UstAchae/K-NVGs-for-Vanilla/releases/tag/v1.1.0) + `Justachae-Addon-K-NVGs-for-Vanilla-1.0.0.zip`

addon 是单独的压缩包，解压到同一个游戏根目录。1.0.0 配 Justachae 2.0.x。装了夜视仪模组却没装配套的 addon 时，ENVG-B 和 F-PANO 的目镜是全黑的，ECOTI 没有热像，主菜单会有提示。

The addons are downloads of their own: extract them into the same game folder. 1.0.0 goes with Justachae 2.0.x. With a night-vision mod but not the addon for it, the eyepieces of the ENVG-B and the F-PANO stay black, the ECOTI shows no thermal picture, and a notice in the main menu says so.

两套带左眼 PVS-14 的货需要 K-3PS-C 的服务端部分（左眼槽位由它提供），没装就不上架。

The two sets with a PVS-14 on the left eye need K-3PS-C's server part, which adds the left-eye slot; without it they are not listed.

### AN/PVS-27 和 UTC XII 的模型 / The AN/PVS-27 and UTC XII models

这两个模型来自 CGTrader，作者 Akinaro 同意在模组里使用，条件是不分享原始模型文件（obj/fbx 等），只以游戏资源包的形式发布。所以压缩包里直接带着它们的游戏资源包，不需要自己购买和生成。

Both models come from CGTrader. Their author, Akinaro, allows them in mods as long as the original files (obj/fbx etc.) are not shared and the models ship in game formats; this download carries them as game asset bundles only, so nothing has to be bought or built.

## 商人卖什么 / What he sells

一级就能买，库存无限。他只卖整套（下表）和夹式瞄具的增高座。黑色的用卢布买，价格是里面所有零件加起来；沙色的和带 ECOTI 的用以物易物，换吃的、喝的、日用品和零件：

| 整套 | 换什么 |
|---|---|
| ENVG-B（沙色，带眼罩） | 四种香烟各 10 包、SurvL 打火机 1 个 |
| RAILINK + F-PANO + 灯（沙色） | GPNVG-18 1 个、T-7 1 个、5 号电池 6 个、工具套组 1 个 |
| RAILINK（沙色，自带灯和频闪灯） | 牙膏 1 个、洗发水 1 瓶、卫生纸 1 卷、肥皂 1 块 |
| AN/PVS-27（沙色） | Tetriz 游戏机 1 台 |
| UTC XII（沙色） | 特殊女郎海报 1 张 |
| ECOTI | 一个用卢布买；另一个换方便面 12 包、应急用水 12 袋、固体燃料 3 个、火柴 2 盒、罐装咖啡豆 1 罐 |
| 凯门鳄头盔 + RAILINK + F-PANO（沙色） | 显卡 3 张、电脑 CPU 3 个、CPU 风扇 6 个、内存条 3 根、损坏的硬盘 2 个、电路板 2 块、电线 5 捆、供电单元 2 个、电源线 2 根、完好的液晶显示屏 1 个、工具套组 2 套 |
| EXFIL 头盔（狼棕色）+ RAILINK + PVS-14 + ECOTI | 便携式除颤器 1 个、LEDX 1 个 |
| EXFIL 头盔（黑色）+ L4G24 + PVS-31A + ECOTI | 五种女郎海报各 1 张 |
| RSASS 整枪 | Viibiin 运动鞋 2 只、飞行员墨镜（绿色镜片）1 副、UX PRO 无檐小便帽 1 顶、战术羊绒帽 1 顶 |
| SR-25 整枪 | 糖 10 包、Majaica 咖啡豆 10 罐、牛奶 5 盒、燕麦片 5 盒、罐装蔬菜泥 5 罐、豌豆罐头 5 罐、黑麦面包块 5 袋 |
| DVL-10 整枪 | 野营斧 1 把、MPL-50 挖掘工具 1 把、旅行包 1 个、苏联毛帽 1 顶、野营燃料桶 1 个 |
| HK 416A5 整枪 | Iskra 和 MRE 口粮各 10 包、0.6 升瓶装水 10 瓶、马宝路香烟 10 包、SurvL 打火机 1 个 |
| PVS-14（左眼） | 马宝路香烟 5 包、打火机 1 个 |
| PVS-14（右眼） | 维生素 1 瓶、布洛芬 1 瓶、0.6 升瓶装水 1 瓶 |

Loyalty 1, unlimited stock, sets and the risers for the clip-on sights only. Black sets for roubles (the sum of their parts); FDE sets and those with ECOTI by barter for the lists above.

黑色整套的价格用到的零件价格：

| 物品 | 价格（卢布，黑色） |
|---|---|
| F-PANO | 40,000,000 |
| ENVG-B | 28,000,000 |
| ECOTI | 16,000,000 |
| UTC XII | 1,800,000 |
| AN/PVS-30 | 950,000 |
| AN/PVS-27 | 900,000 |
| RAILINK（不算灯；整套连灯 237,000） | 83,000 |
| HEL-STAR 频闪灯 | 50,000 |
| HL2-A 头灯 | 38,000 |
| MPLS 灯 | 16,000 |
| ENVG-B 眼罩 | 3,000 |
| 增高座：短 / 中 / 长（黑色、沙色都用卢布买） | 2,000 / 2,500 / 3,000 |

作为参照：游戏里 T-7 热成像目镜卖 17,388,000 卢布，最贵的热成像瞄具 FLIR RS-32 卖 676,550 卢布。

- **夜视仪**：ENVG-B（黑色、沙色，带眼罩）；F-PANO 装在 RAILINK 上（黑色、沙色，带灯和频闪灯）；单独的 RAILINK（黑色、沙色）。灯和频闪灯是 RAILINK 的一部分，不单独卖。
- **头盔整套**：凯门鳄头盔 + RAILINK + F-PANO；EXFIL 头盔（狼棕色）+ RAILINK + PVS-14 + ECOTI；EXFIL 头盔（黑色）+ RAILINK + F-PANO；EXFIL 头盔（黑色）+ L4G24 + PVS-31A + ECOTI。
- **ECOTI**：单独的 ECOTI 夹式热像仪（两个：一个卢布，一个以物易物）。
- **夹式瞄具**：AN/PVS-27（黑色、沙色）、AN/PVS-30、UTC XII（黑色、沙色）。
- **增高座**：短、中、长三种皮卡汀尼增高座（黑色、沙色），垫在夹式瞄具下面，可以叠加。
- **PVS-14**：Norotos 支架 + 双燕尾槽 + PVS-14。

- **Night vision**: ENVG-B (black, FDE, with eyecup); F-PANO on a RAILINK (black, FDE, with lights and strobes); RAILINK on its own (black, FDE). The lights and strobes are part of the RAILINK and are not sold alone.
- **Helmet sets**: Caiman + RAILINK + F-PANO; EXFIL (coyote) + RAILINK + PVS-14 + ECOTI; EXFIL (black) + RAILINK + F-PANO; EXFIL (black) + L4G24 + PVS-31A + ECOTI.
- **ECOTI** on its own.
- **Clip-on sights**: AN/PVS-27 (black, FDE), AN/PVS-30, UTC XII (black, FDE).
- **Risers**: short, medium and long Picatinny risers (black, FDE) that go under a clip-on sight and stack.
- **PVS-14**: Norotos mount + dual dovetail + PVS-14.

- **整枪**：RSASS、SR-25、DVL-10、HK 416A5，各装一个夹式瞄具。
- **Rifles**: RSASS, SR-25, DVL-10 and HK 416A5, each with a clip-on sight.

## 改货单 / Changing the goods

货单在 `trader/db/goods.json`，由 `trader/scripts/export_case.py` 从存档里 THICC 物品箱中的东西导出（只读存档）：

```
python trader/scripts/export_case.py <存档.json> trader/db/goods.json
```

## 源码 / Source

Justachae 的全部源码都在这个仓库里 / All of Justachae's source is in this repository:

| 文件夹 / Folder | 内容 / What |
| --- | --- |
| `trader/` | 商人（服务端）/ the trader (server) |
| `client/` | Justachae 客户端插件（所有物品），以及接入两个夜视仪模组的附加件 / the client plugin for every item, and the addons for the two night-vision mods |
| `items/envgb/` | ENVG-B（客户端、服务端、物品制作脚本）/ client, server, item scripts |
| `items/fpano/` | F-PANO 和 RAILINK |
| `items/ecoti/` | ECOTI |
| `items/cliponsight/` | 夹式瞄具 AN/PVS-27、AN/PVS-30、UTC XII 和导轨增高座 / clip-on sights and risers |
| `collection/` | 把商人和物品的服务端部分合成一个服务端模组 / joins the server parts into one server mod |

`items/` 下的四个文件夹原本是单独的仓库（K-ENVG-B、K-FPANO、K-ECOTI、K-ClipOnSight），连同提交历史合并了进来。购买的原始模型文件不在仓库里，只发布游戏资源包。

The four folders under `items/` were separate repositories (K-ENVG-B, K-FPANO, K-ECOTI, K-ClipOnSight), merged in with their history. Purchased source models are never committed; only game asset bundles are shipped.

## 构建 / Build

```
python tools/repoint.py            把模型资源包指向 5.0.0 的游戏资源 / re-points the model bundles to the 5.0.0 game
sh tools/build_server.sh           服务端 / the server parts
sh tools/build_client.sh           客户端和附加件 / the client and its addons
python package.py 2.0.0            打包到 dist/ / packs into dist/
```

着色器资源包用 Unity 2022.3 从 `client/Unity` 生成（`BuildShaders.Build`）。游戏文件夹在 `Directory.Build.props` 和两个脚本里设置。版本号要和 `collection/ServerSource/Metadata.cs`、`client/Plugin.cs` 里的一致，不一致会停下。

The shader bundle is built from `client/Unity` with Unity 2022.3 (`BuildShaders.Build`). The game folder is set in `Directory.Build.props` and in the two scripts. The version must match `collection/ServerSource/Metadata.cs` and `client/Plugin.cs`, or packing stops.

## 许可证 / Licence

代码和着色器用 [MIT](LICENSE)。模型、贴图和图片不在其中，见 [MODELS-LICENSE.txt](MODELS-LICENSE.txt)。

The code and shaders are under [MIT](LICENSE). The models, textures and pictures are not: see [MODELS-LICENSE.txt](MODELS-LICENSE.txt).

## 模型来源 / Model credits

各物品的模型来源和许可见 `items/` 下各自文件夹的 README。ECOTI 是 3D Military Assets（3DMA）的模型，只以游戏资源包的形式发布，不包含原始模型文件。

AN/PVS-27 和 UTC XII：CGTrader 的 [PVS27 Magnum Universal Night Sight](https://www.cgtrader.com/3d-models/military/other/pvs27-magnum-universal-night-sight) 和 [UTCx Thermal Weapon Sight](https://www.cgtrader.com/3d-models/military/other/utcx-thermal-weapon-sight)，作者 Akinaro 于 2026-11-26 同意以游戏资源包形式使用，不包含原始模型文件。感谢 Akinaro。

See the README in each folder under `items/` for its model sources and terms. The AN/PVS-27 and UTC XII use CGTrader's PVS27 Magnum Universal Night Sight and UTCx Thermal Weapon Sight, by Akinaro, used with his permission (2026-11-26) as game asset bundles only (no source files); thanks to Akinaro. The ECOTI model is from 3D Military Assets (3DMA), shipped only as a game asset bundle; no source model files are included.
