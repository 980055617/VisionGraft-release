# Third-party notices

このリポジトリに含まれる、作者以外のものとそのライセンスです。ここに挙げたものは `LICENSE`（MIT）の対象外で、それぞれのライセンスに従います。

## モデル

### 2ТЭ116УД（ディーゼル機関車）

- ファイル: `Assets/Resources/Models/Else/Sources/DieselLocomotive.glb`（Else 06 の prefab から参照）
- 作者: Leafia dev.（https://sketchfab.com/Leaf_dev）
- 出典: https://sketchfab.com/3d-models/2116-dba7a07e293d41a4922ea00bcbfbe804
- ライセンス: CC BY 4.0（https://creativecommons.org/licenses/by/4.0/）
- 変更: glb ファイルは変更していません。

## ライブラリ

### UniVRM（`Packages/com.vrmc.gltf`、`Packages/com.vrmc.vrm`、0.131.0）

- 出典: https://github.com/vrm-c/UniVRM
- ライセンス: MIT License
- `Packages/com.vrmc.gltf/LICENSE.md`: Copyright (c) 2018 ousttrue

### K4os.Compression.LZ4 / K4os.Compression.LZ4.Streams / K4os.Hash.xxHash（`Assets/Plugins/K4os`、`Assets/Plugins/Android/K4os`）

- 出典: https://github.com/MiloszKrajewski/K4os.Compression.LZ4
- ライセンス: MIT License
- Copyright: Milosz Krajewski

### System.Buffers / System.IO.Pipelines / System.Memory / System.Runtime.CompilerServices.Unsafe（`Assets/Plugins/K4os`、`Assets/Plugins/Android/K4os`）

- 出典: https://github.com/dotnet/runtime
- ライセンス: MIT License
- Copyright: © Microsoft Corporation

### TextMesh Pro（`Assets/TextMesh Pro`）

- Unity Technologies のパッケージの資産です。Unity Companion License に従います。
- `Examples & Extras/Fonts` のフォントは、同じフォルダにあるそれぞれのライセンスのファイル（SIL Open Font License・Apache License など）に従います。

### Meta XR SDK

- 同梱していません。`Packages/manifest.json` の指定により、Package Manager が Meta のライセンスのもとで取得します。

## データの定義

### SMAL

- 動物の関節の名前と親子関係は SMAL（Zuffi, Kanazawa, Jacobs, Black. "3D Menagerie: Modeling the 3D Shape and Pose of Animals", CVPR 2017）の定義に従います。
- SMAL のモデルとその値（基準の骨格の関節位置など）は同梱していません。SMAL の入手とライセンスは https://is.mpg.de/code/smal を参照してください。

## AI で生成したモデル

- `Assets/MeshyModels` と `Assets/Models/dog.fbx` のモデルは、作者が Meshy（https://www.meshy.ai）の有料プランで生成したものです。
