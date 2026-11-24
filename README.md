# K-Justachae

独立商人 Justachae，用于 SPT 4.1.6。一个压缩包里包含商人和他卖的物品模组：ENVG-B、F-PANO、ECOTI 和夹式瞄具（AN/PVS-27、AN/PVS-30、UTC XII）。

The trader Justachae for SPT 4.1.6. One download holds the trader and the item mods he sells: ENVG-B, F-PANO, ECOTI and the clip-on sights (AN/PVS-27, AN/PVS-30, UTC XII).

## 0.3.1 beta 1：测试版

这是测试版本，还在游戏里测试中，可能会有改动或问题，发现不对的地方欢迎反馈。

This is a test version: things may change or break. Please report what looks wrong.

## 安装 / Install

关掉游戏和服务端，把压缩包里的 `BepInEx` 和 `SPT_Runtime` 两个文件夹解压到游戏根目录（和 `EscapeFromTarkov.exe` 同一层），覆盖同名文件。

Close the game and the server, then extract the `BepInEx` and `SPT_Runtime` folders into the game folder (next to `EscapeFromTarkov.exe`), replacing files of the same name.

| 包含的模组 | 版本 |
|---|---|
| Justachae（商人） | 0.3.1 |
| [K-ENVG-B](https://github.com/UstAchae/K-ENVG-B) | 0.73.5 |
| [K-FPANO](https://github.com/UstAchae/K-FPANO) | 0.2.68 |
| K-ECOTI | 0.1.18 |
| [K-ClipOnSight](https://github.com/UstAchae/K-ClipOnSight) | 0.2.0 |

单独装过这些模组也没关系，文件夹同名，直接覆盖。这些物品原来在维和部队的售卖不变。
Already have some of these installed? The folders have the same names; just overwrite. Their Peacekeeper listings stay as they are.

## 商人卖什么 / What he sells

只卖装好的整套，一级就能买，库存无限，用卢布付款，价格是这一套所有零件的手册价相加。不上跳蚤市场。

Only assembled sets: loyalty 1, unlimited stock, roubles, priced at the sum of all parts' handbook prices. Not on the flea market.

- **夜视仪**：ENVG-B（黑色、沙色，带眼罩）；F-PANO 装在 RAILINK 上（黑色、沙色，带灯和频闪灯）；单独的 RAILINK。
- **头盔整套**：凯门鳄头盔 + RAILINK + F-PANO；EXFIL 头盔（狼棕色）+ RAILINK + PVS-14 + ECOTI。
- **ECOTI**：单独的 ECOTI 夹式热像仪。
- **夹式瞄具**：AN/PVS-27（黑色、沙色）、AN/PVS-30、UTC XII（黑色、沙色）。
- **PVS-14**：Norotos 支架 + 双燕尾槽 + PVS-14。

- **Night vision**: ENVG-B (black, FDE, with eyecup); F-PANO on a RAILINK (black, FDE, with lights and strobes); RAILINK on its own.
- **Helmet sets**: Caiman + RAILINK + F-PANO; EXFIL (coyote) + RAILINK + PVS-14 + ECOTI.
- **ECOTI** on its own.
- **Clip-on sights**: AN/PVS-27 (black, FDE), AN/PVS-30, UTC XII (black, FDE).
- **PVS-14**: Norotos mount + dual dovetail + PVS-14.

### 需要 WTT-ContentBackport 的整套 / Sets that need WTT-ContentBackport

还有 3 套用到了 WTT-ContentBackport 里的零件（不包含在本压缩包里）。装了它就卖，没装就自动不上架，其他照常。
Three more sets use parts from WTT-ContentBackport (not in this download). They are listed only when it is installed.

- EXFIL 头盔（黑色）+ RAILINK + F-PANO（护颚、头盔罩）
- EXFIL 头盔（黑色）+ PVS-31A + ECOTI（L4G24 支架、PVS-31A）
- HK 416A5（RAL 8000）整枪

另外还卖三把原版枪的整套：RSASS、SR-25、DVL-10，各装一个夹式瞄具。
Also three assembled rifles built from base-game parts: RSASS, SR-25 and DVL-10, each with a clip-on sight.

## 改货单 / Changing the goods

货单在 `trader/db/goods.json`，由 `trader/scripts/export_case.py` 从存档里 THICC 物品箱中的东西导出（只读存档）：

```
python trader/scripts/export_case.py <存档.json> trader/db/goods.json
```

## 构建 / Build

```
dotnet build trader -c Release -p:SptPath=<SPT_Runtime 文件夹>
python package.py 0.3.0-beta.1 <游戏文件夹>
```

`package.py` 把商人和游戏里已装好的四个物品模组打成 `dist/K-Justachae-<版本>.zip`。

## 模型来源 / Model credits

物品模组各自的模型来源和许可见各自的仓库。ECOTI 是 3D Military Assets（3DMA）的模型，只以游戏资源包的形式发布，不包含原始模型文件。

See each item mod's repository for its model sources and terms. The ECOTI model is from 3D Military Assets (3DMA), shipped only as a game asset bundle; no source model files are included.
