using System.Collections.Generic;
using UnityEngine;

// animalHoldPoseWhileLeavingAtSide（2026-12-11、既定 OFF、Core.cs のフラグの説明を参照）:
// 画面の左右の端に掛かって出ていく間、端に掛かる前の最後の SMAL の向きと曲げを保つ。
// 位置（anchor・bbox）は今までどおりデータに従うので、体は姿勢を保ったまま端の外へ滑っていく。
// 12-11 昼の 2 案（ユーザー「両方撮って見せて」）:
//   ① animalEdgeHoldOrientationOnly: 保つのは向き（globalOrient）だけ。曲げ（body_pose）はデータのまま。
//   ② animalEdgeHoldStartWidthFraction < 1: 保ち始めを、見えている幅が端に着いたコマの幅のこの割合より細くなるコマまで遅らせる。
// 「保つコマ」と「保たないコマ」の姿勢は、中心 5tap と tick の補間で混ぜない（IsAnimalEdgeHoldBoundary。保ち始めの直前に、崩れたコマが窓から混ざらないように）。
public partial class StreamingStereoVideoPlayer
{
    private sealed class AnimalEdgeHoldState
    {
        public int lastFrame = -1;
        public int heldFrame = -1;
        public int heldShot = -1;
        public bool hasHeld;
        public AnimalSmalPose held;
        public bool holding;
    }

    private readonly Dictionary<uint, AnimalEdgeHoldState> animalEdgeHoldByTrack = new Dictionary<uint, AnimalEdgeHoldState>();
    private readonly List<MetaObj> animalEdgeHoldScanObjects = new List<MetaObj>(16);
    // (trackId, frame) → そのコマを保つか。データは変わらないので、bundle（manifest）か設定が変わったときだけ捨てる。
    private readonly Dictionary<long, bool> animalEdgeHeldFrameCache = new Dictionary<long, bool>();
    private object animalEdgeHeldCacheOwner;
    private float animalEdgeHeldCacheFraction = float.NaN;
    private float animalEdgeHeldCacheLeaveSeconds = float.NaN;

    // hasSmalPose が偽のコマ（SMAL block が無く joints はあるコマ）でも、出ていく間なら保った姿勢を返して真にする。
    // joints も無いコマ（flags 0）は TryBuildAnimalPoseWorld が偽でここまで来ない（骨は前の tick のまま）。
    private bool ApplyAnimalLeavingSideHold(MetaObj obj, int frame, bool hasSmalPose, ref AnimalSmalPose pose)
    {
        if (!animalEdgeHoldByTrack.TryGetValue(obj.trackId, out AnimalEdgeHoldState st) || st == null)
        {
            st = new AnimalEdgeHoldState();
            animalEdgeHoldByTrack[obj.trackId] = st;
        }

        // 巻き戻し（ループ・シーク）では保った姿勢を捨てる。
        if (frame < st.lastFrame)
        {
            st.hasHeld = false;
            st.heldFrame = -1;
            st.holding = false;
        }

        st.lastFrame = frame;
        int shot = shotBoundaries.ResolveShotIndex(frame);
        int window = ResolveAnimalEdgeHoldWindowFrames();

        if (!IsAnimalEdgeHeldFrame(obj.trackId, frame))
        {
            if (st.holding)
            {
                Debug.Log($"[EDGEHOLD] end track={obj.trackId} f={frame}");
                st.holding = false;
            }

            if (hasSmalPose && pose.hasGlobalOrient && pose.bodyPose != null)
            {
                st.held = pose;
                st.held.bodyPose = (Quaternion[])pose.bodyPose.Clone();
                st.held.skipSmoothingMask = 0;
                st.held.rootUprightWeight = 0f;
                st.held.tailOverrideWeight = 0f;
                st.held.tailOverrideLocal = null;
                st.heldFrame = frame;
                st.heldShot = shot;
                st.hasHeld = true;
            }

            return hasSmalPose;
        }

        bool heldUsable = st.hasHeld && st.heldShot == shot && frame - st.heldFrame <= window + 1;
        if (!heldUsable)
        {
            return hasSmalPose;
        }

        if (!st.holding)
        {
            Debug.Log($"[EDGEHOLD] start track={obj.trackId} f={frame} heldFrom={st.heldFrame} side={ResolveBodyFrameOutClipSide(obj)} " +
                      $"w={obj.bboxW} hasSmal={hasSmalPose} orientOnly={animalEdgeHoldOrientationOnly} startWidthFraction={animalEdgeHoldStartWidthFraction:F2}");
            st.holding = true;
        }

        if (hasSmalPose && pose.bodyPose != null && pose.bodyPose.Length == st.held.bodyPose.Length)
        {
            pose.hasGlobalOrient = true;
            pose.globalOrient = st.held.globalOrient;
            if (!animalEdgeHoldOrientationOnly)
            {
                pose.bodyPose = (Quaternion[])st.held.bodyPose.Clone();
            }

            return true;
        }

        // SMAL の無いコマ: 保った姿勢をそのまま使う（camRotation も端に掛かる前のもの。画面は動かない）。
        pose = st.held;
        pose.bodyPose = (Quaternion[])st.held.bodyPose.Clone();
        return true;
    }

    // 中心 5tap・tick の補間で、center と neighbor の片方だけが「保つコマ」なら混ぜない。
    private bool IsAnimalEdgeHoldBoundary(uint trackId, int center, int neighbor)
    {
        return animalHoldPoseWhileLeavingAtSide && IsAnimalEdgeHeldFrame(trackId, center) != IsAnimalEdgeHeldFrame(trackId, neighbor);
    }

    private int ResolveAnimalEdgeHoldWindowFrames()
    {
        return Mathf.Max(1, Mathf.RoundToInt(bodyFrameOutLeaveWithinSeconds * ResolveMetaFps()));
    }

    // そのコマを保つか: bbox が左右の端に掛かり、その先 bodyFrameOutLeaveWithinSeconds 以内（同じ shot の中）で track が消える。
    // ②（animalEdgeHoldStartWidthFraction < 1）なら、さらに幅が「端に着いたコマ（同じ側に掛かり続けている区間の最初）の幅 × 割合」より細い。
    private bool IsAnimalEdgeHeldFrame(uint trackId, int frame)
    {
        if (!ReferenceEquals(animalEdgeHeldCacheOwner, manifest) ||
            animalEdgeHeldCacheFraction != animalEdgeHoldStartWidthFraction ||
            animalEdgeHeldCacheLeaveSeconds != bodyFrameOutLeaveWithinSeconds)
        {
            animalEdgeHeldFrameCache.Clear();
            animalEdgeHeldCacheOwner = manifest;
            animalEdgeHeldCacheFraction = animalEdgeHoldStartWidthFraction;
            animalEdgeHeldCacheLeaveSeconds = bodyFrameOutLeaveWithinSeconds;
        }

        long key = ((long)trackId << 32) | (uint)frame;
        if (animalEdgeHeldFrameCache.TryGetValue(key, out bool cached))
        {
            return cached;
        }

        bool held = ComputeAnimalEdgeHeldFrame(trackId, frame);
        animalEdgeHeldFrameCache[key] = held;
        return held;
    }

    private bool ComputeAnimalEdgeHeldFrame(uint trackId, int frame)
    {
        int numFrames = (int)metaHeader.numFrames;
        if (frame < 0 || frame >= numFrames || !TryFindTrackObjectForEdgeHold(trackId, frame, out MetaObj obj))
        {
            return false;
        }

        int side = ResolveBodyFrameOutClipSide(obj);
        if (side == 0)
        {
            return false;
        }

        int shot = shotBoundaries.ResolveShotIndex(frame);
        int window = ResolveAnimalEdgeHoldWindowFrames();
        bool leaving = false;
        for (int f = frame + 1; f <= frame + window && f < numFrames; f++)
        {
            if (shotBoundaries.ResolveShotIndex(f) != shot)
            {
                break;
            }

            if (!TryFindTrackObjectForEdgeHold(trackId, f, out _))
            {
                leaving = true;
                break;
            }
        }

        if (!leaving)
        {
            return false;
        }

        float fraction = animalEdgeHoldStartWidthFraction;
        if (fraction >= 1f)
        {
            return true;
        }

        // 端に着いたコマ: 同じ shot・同じ側に掛かったまま track が続いている区間の最初のコマ。
        int touchWidth = obj.bboxW;
        for (int f = frame - 1; f >= 0 && shotBoundaries.ResolveShotIndex(f) == shot; f--)
        {
            if (!TryFindTrackObjectForEdgeHold(trackId, f, out MetaObj prev) || ResolveBodyFrameOutClipSide(prev) != side)
            {
                break;
            }

            touchWidth = prev.bboxW;
        }

        return obj.bboxW < fraction * touchWidth;
    }

    // animalHoldOrientationWhileEnteringAtSide（2026-12-11 15 時、既定 OFF、Core.cs の説明）: 入ってくる間は、初めて端から離れたコマの向きを使う。
    private readonly Dictionary<long, int> animalEdgeEnteringSourceCache = new Dictionary<long, int>();
    private readonly HashSet<long> animalEdgeEnteringLogged = new HashSet<long>();
    private object animalEdgeEnteringCacheOwner;
    private float animalEdgeEnteringCacheLeaveSeconds = float.NaN;

    private void ApplyAnimalEnteringSideOrientation(MetaObj obj, int frame, ref AnimalSmalPose pose)
    {
        int source = ResolveAnimalEdgeEnteringSourceFrame(obj.trackId, frame);
        if (source < 0 || !TryGetAnimalSmalPoseLoaded(source, obj.trackId, out AnimalSmalPose src) || !src.hasGlobalOrient)
        {
            return;
        }

        Quaternion orient = centeredSmalRootFilter ? BuildCenteredSmalGlobalOrient(source, obj.trackId, src.globalOrient) : src.globalOrient;
        long key = ((long)obj.trackId << 32) | (uint)frame;
        if (animalEdgeEnteringLogged.Add(key))
        {
            Debug.Log($"[EDGEENTER] track={obj.trackId} f={frame} orientFrom={source} w={obj.bboxW}");
        }

        pose.hasGlobalOrient = true;
        pose.globalOrient = orient;
    }

    // 入ってくるコマなら、その先で初めて端から離れたコマを返す。違えば -1。
    // 入ってくる = bbox が左右の端に掛かり、その前（同じ shot・bodyFrameOutLeaveWithinSeconds 以内）に、同じ側に掛かったまま遡って track の居ないコマがある。
    // 端から離れる前に track が消える（すぐ出ていく）なら -1。
    private int ResolveAnimalEdgeEnteringSourceFrame(uint trackId, int frame)
    {
        if (!ReferenceEquals(animalEdgeEnteringCacheOwner, manifest) || animalEdgeEnteringCacheLeaveSeconds != bodyFrameOutLeaveWithinSeconds)
        {
            animalEdgeEnteringSourceCache.Clear();
            animalEdgeEnteringCacheOwner = manifest;
            animalEdgeEnteringCacheLeaveSeconds = bodyFrameOutLeaveWithinSeconds;
        }

        long key = ((long)trackId << 32) | (uint)frame;
        if (animalEdgeEnteringSourceCache.TryGetValue(key, out int cached))
        {
            return cached;
        }

        int result = ComputeAnimalEdgeEnteringSourceFrame(trackId, frame);
        animalEdgeEnteringSourceCache[key] = result;
        return result;
    }

    private int ComputeAnimalEdgeEnteringSourceFrame(uint trackId, int frame)
    {
        int numFrames = (int)metaHeader.numFrames;
        if (frame < 0 || frame >= numFrames || !TryFindTrackObjectForEdgeHold(trackId, frame, out MetaObj obj))
        {
            return -1;
        }

        int side = ResolveBodyFrameOutClipSide(obj);
        if (side == 0)
        {
            return -1;
        }

        int shot = shotBoundaries.ResolveShotIndex(frame);
        int window = ResolveAnimalEdgeHoldWindowFrames();
        bool entered = false;
        for (int f = frame - 1; f >= 0 && f >= frame - window; f--)
        {
            if (shotBoundaries.ResolveShotIndex(f) != shot)
            {
                break;
            }

            if (!TryFindTrackObjectForEdgeHold(trackId, f, out MetaObj prev))
            {
                entered = true;
                break;
            }

            if (ResolveBodyFrameOutClipSide(prev) != side)
            {
                break;
            }
        }

        if (!entered)
        {
            return -1;
        }

        for (int f = frame + 1; f <= frame + window && f < numFrames; f++)
        {
            if (shotBoundaries.ResolveShotIndex(f) != shot || !TryFindTrackObjectForEdgeHold(trackId, f, out MetaObj next))
            {
                return -1;
            }

            if (ResolveBodyFrameOutClipSide(next) == 0)
            {
                return f;
            }
        }

        return -1;
    }

    private bool TryFindTrackObjectForEdgeHold(uint trackId, int frame, out MetaObj found)
    {
        found = default(MetaObj);
        if (!TryReadFrameObjects(frame, animalEdgeHoldScanObjects))
        {
            return false;
        }

        for (int i = 0; i < animalEdgeHoldScanObjects.Count; i++)
        {
            if (animalEdgeHoldScanObjects[i].trackId == trackId)
            {
                found = animalEdgeHoldScanObjects[i];
                return true;
            }
        }

        return false;
    }
}
