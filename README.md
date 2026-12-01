# VisionGraft

Meta Quest 向けのステレオ動画プレイヤーです。別の Python プロジェクトで作った bundle（`.svb`）を読み込み、動画に映っている人・動物・物を 3D モデルに置き換えて、フレームごとに動画の姿勢へ追従させます。修士論文の研究のために作った実装です。

A stereo video player for Meta Quest. It loads a `.svb` bundle (stereo video + per-frame positions and poses of detected people, animals and objects, produced by a separate Python pipeline) and replaces those objects with 3D models that follow the video's poses frame by frame.

## 動作環境

- Unity 6000.0.60f1（Universal Render Pipeline 17）
- Meta XR SDK 81（`Packages/manifest.json` から Package Manager が取得します。同梱していません）
- Meta Quest（Android ビルド）
- Git LFS（FBX は LFS で管理しています）

## 開き方

1. `git lfs install` を済ませてから clone します。
2. Unity Hub で 6000.0.60f1 を使って開きます。
3. 再生するには `.svb` を `Assets/StreamingAssets/` に置きます（この公開版には入っていません）。

## シーン

| シーン | 内容 |
|---|---|
| `HomeScene` | 起動直後の入口。「自由に見る」と「被験者実験」を選びます |
| `ViewerScene` | bundle を選んで自由に見ます（「自由に見る」の行き先） |
| `ExperimentScene` | 被験者実験の進行（パネル・順番・記録）。決まった 6 本の bundle を前提にしていて、それらは同梱していません |
| `TrialScene` | 被験者実験の試行ごとに読み込む動画のプレイヤー |

## この公開版に入っていないもの

### bundle（`.svb`）

動画を含むため同梱していません。`.svb` は ZIP 形式で、次のものが入っています。

| エントリ | 内容 |
|---|---|
| `video.mp4` | ステレオ動画（左右の目の映像） |
| `manifest.json` | 解像度・fps・FOV・座標系など |
| `meta.bin` | フレームごとの検出物の位置・関節・SMPL / SMAL の姿勢 |

配置と姿勢の追従には `meta.bin` と `manifest.json` だけを使います。

### 外部のモデル

外部のモデルは入れていません。`Assets/Resources/Models/model_index.txt` には番号が残っていますが、対応する prefab はありません（読み込み時に `[Model] 読めません` の警告を出して飛ばします）。外部のモデルを入手して入れても、この番号の prefab（骨の対応付けを含む）は同梱していないため、そのままでは使えません。

| 番号 | 元のモデル |
|---|---|
| Human 00〜05・08〜13 | Unity Asset Store のキャラクター集 |
| Human 07 | Mixamo のキャラクター |
| Human 14〜16 | RenderPeople の無料モデル |
| Animal 01〜26・28〜51 | 別途購入した動物モデル集 |
| Animal 27 | Unity Asset Store の犬のモデル |
| Else 00〜05 | Unity Asset Store のボール |
| Else 06 | 機関車「2ТЭ116УД」（Leafia dev.、CC BY 4.0）: https://sketchfab.com/3d-models/2116-dba7a07e293d41a4922ea00bcbfbe804 |
| Else 07〜15 | Unity Asset Store の車 |

人のジェスチャの動き（`Assets/Animations/InteractiveMotion/Human`）も Mixamo のため入れていません。

### SMAL の基準の骨格の値

動物の姿勢は、AniMer が出す SMAL（Zuffi et al., CVPR 2017）の 35 関節の姿勢で動かします。そのために SMAL の基準の骨格（betas = 0 の関節の位置）を使いますが、SMAL のライセンスはモデルの全体・一部の再配布を認めていないため、値は入れていません。

- `Assets/Scripts/StereoPlayer/SmalRestSkeleton.cs` の `Joints` が空（全部 0）になっています。
- 空の間は SMAL を使った姿勢の適用を行わず、キーポイントの経路で姿勢を当てます（起動時に一度警告を出します）。
- SMAL を入手した人は、モデルの関節の配列 J（35 × 3、betas = 0、SMAL のモデル座標: +X が尾から頭、+Y が左、+Z が上）を `SmalNativeJointNames`（`AnimalSmalNativeRig.cs`）と同じ並びで `Joints` に入れてください。値を入れた版は再配布しないでください。
- 空のままだと、SMAL の値を使う EditMode のテスト（少なくとも `AnimalLyingPoseTests`）は失敗します。

関節の名前と親子関係は SMAL の定義に従っています。

## 入っているモデル

- Meshy で作ったモデル（Human 17〜20、Animal 00・52〜55、Else 16〜25）。作者のアカウント（有料プラン）で生成したものです。
- Else 26・27 のボール（バレー・野球）: 計算で作ったモデルです（名前に Meshy と付いていますが、Meshy では生成していません）。

## ライセンス

自作のコード・シェーダ・シーンなどは MIT License です（`LICENSE`）。次のものは MIT の対象外です。

- 外部のライブラリ・モデル（`THIRD_PARTY_NOTICES.md`）
- SMAL の値（同梱していません）
