# K-ECOTI

Safran DSI AN/PAS-29B ECOTI（增强型夹式热像仪），用于 SPT 4.1.6：卡在 PVS-14 或 PVS-31A 的物镜上，在那个目镜里画一个 30° 视场的圆，里面是热像。

Safran DSI AN/PAS-29B ECOTI (enhanced clip-on thermal imager) for SPT 4.1.6: clamps onto a PVS-14's or PVS-31A's objective and lays a 30 degree thermal circle into that eyepiece.

## 开发中

物品和服务端已做好（0.1.0）；热像客户端和 K-3PS-C 的目镜接入还在做。

## 热像是怎么画的

- 按真实的方式画：在 ECOTI 的热像物镜处放一台相机拍场景，朝向和眼睛一致。近处的枪和手出现在物镜看到的位置，枪后面的景物也能看到。

- 掉帧的原因：真实画法要在物镜处多放一台相机，把整个场景（所有物体、灯光）每帧再画一遍，相当于游戏多画一个画面，所以戴上放下后帧率会比不戴低，场景越复杂、显卡越吃紧，差得越多。想要帧率可以在 F12 高级里关掉「热像从物镜位置拍（真实画法）」：热像改用眼睛这台相机已经画好的画面，不多画，但近处的枪和手不会偏到物镜看到的位置。

## 物品

- **ECOTI**：维和部队出售，$1400，LL3。
- 装在 **PVS-14** 的新槽「夹式热像」上；装了 WTT-ContentBackport 时，也能装在它的 **PVS-31A** 左右任一镜筒上（同时只能装一个）。没装 WTT 不影响。
- 自带电池，一直有电。
- 真机参数：640×480、60 Hz 非制冷热像，视场 30°。
- 六种模式（← → 切换）：全热像·白热、全热像·黑热、巡逻·白热、巡逻·黑热、轮廓·白热、轮廓·黑热。热像是投进夜视管里的光，黑热轮廓也照 Safran 的演示视频画成亮线（冷的一侧发亮）。

## 模型来源

- **ECOTI**：3D Military Assets（3DMA）的 Safran DSI AN/PAS-29B ECOTI 模型。只以游戏资源包的形式发布，不包含原始模型文件。感谢 3D Military Assets。

## 仓库（开发用）

- `item/` - `export_parts.py` (Blender export), `prepare.py` (Unity frame, the clamp ring's frame as the root, thermal lens marker `ecoti_thermal_lens`, textures), `Unity/Assets/Editor/EcotiBuilder.cs` (bundle), `finalize.py` (game shader).
- `server/` - SPT server mod (item, trader, the hosts' slots), `install.py`.
- `package.py` - the release zip.

The purchased model sources are never committed.
