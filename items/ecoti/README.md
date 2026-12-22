# K-ECOTI

Safran DSI AN/PAS-29B ECOTI（增强型夹式热像仪），用于 SPT 4.1.6：卡在 PVS-14、GPNVG-18 或 PVS-31A 的物镜上，在那个目镜里画一个 30° 视场的圆，里面是热像。

Safran DSI AN/PAS-29B ECOTI (enhanced clip-on thermal imager) for SPT 4.1.6: clamps onto a PVS-14's, GPNVG-18's or PVS-31A's objective and lays a 30 degree thermal circle into that eyepiece.

## 开发中

物品和服务端已做好（0.1.0）；热像客户端和 K-3PS-C 的目镜接入还在做。

## 热像是怎么画的

- 只用一台相机：热像直接取自眼睛看到的那一帧画面，不再为热像把场景另画一遍，所以比上一版省显卡。窗户玻璃只在热像自己的副本里处理，不影响游戏画面。
- 代价：热像从眼睛的位置看，枪、手和瞄具外壳挡住的地方，热像里也看不到后面；红点和全息的玻璃，巡逻和轮廓模式下能看到后面，全热像模式下会挡住；轮廓模式下用倍镜瞄准时，镜片里显示后面的轮廓，但不随倍镜放大。

## 物品

- **ECOTI**：维和部队出售，$1400，LL3。
- 装在 **PVS-14** 的新槽「夹式热像」上，或 **GPNVG-18** 中间两个镜筒的任意一个上（同时只能装一个）；装了 WTT-ContentBackport 时，也能装在它的 **PVS-31A** 左右任一镜筒上（同时只能装一个）。没装 WTT 不影响。
- 自带电池，一直有电。
- 真机参数：640×480、60 Hz 非制冷热像，视场 30°。
- 六种模式（← → 切换）：全热像·白热、全热像·黑热、巡逻·白热、巡逻·黑热、轮廓·白热、轮廓·黑热。巡逻模式下夜视画面不变，只有比空气热的东西显出来，脸和手最明显，其次裤子、上衣，枪基本不显；白热按 Safran 的演示视频（3:12）量的亮度做，黑热没有实拍可对照，是按同样的比例压暗。热像是投进夜视管里的光，黑热轮廓也照 Safran 的演示视频画成亮线（冷的一侧发亮）。

## 模型来源

- **ECOTI**：3D Military Assets（3DMA）的 Safran DSI AN/PAS-29B ECOTI 模型。只以游戏资源包的形式发布，不包含原始模型文件。感谢 3D Military Assets。

## 仓库（开发用）

- `item/` - `export_parts.py` (Blender export), `prepare.py` (Unity frame, the clamp ring's frame as the root, thermal lens marker `ecoti_thermal_lens`, textures), `Unity/Assets/Editor/EcotiBuilder.cs` (bundle), `finalize.py` (game shader).
- `server/` - SPT server mod (item, trader, the hosts' slots), `install.py`.
- `package.py` - the release zip.

The purchased model sources are never committed.
