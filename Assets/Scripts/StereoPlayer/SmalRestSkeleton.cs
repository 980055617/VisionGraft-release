using UnityEngine;

// SMAL（Max Planck Institute for Intelligent Systems の動物の形のモデル）の基準の骨格（betas = 0）の 35 関節の位置。
// 座標は SMAL のまま（+X が尾から頭、+Y が左、+Z が上）。並びは AnimalSmalNativeRig.cs の SmalNativeJointNames と同じ。
//
// SMAL のライセンスはモデルの全体・一部の再配布を認めていないため、公開版には値を入れていない（全部 0）。
// 値が無い間は IsProvided が偽になり、動物の姿勢は SMAL FK を通らず keypoint の経路で当てる。
// SMAL を入手したら、モデルの関節の配列 J（35 x 3、betas = 0）をこの並びで Joints に入れる（README の SMAL の節）。
// 背骨・首・尾の区間、脚・頭・尾の向きはここから計算する（AnimalSmalFkApplier.cs）。
internal static class SmalRestSkeleton
{
    public static readonly Vector3[] Joints = new Vector3[35];

    private static bool warnedMissing;

    public static bool IsProvided
    {
        get
        {
            for (int i = 0; i < Joints.Length; i++)
            {
                if (Joints[i] != Vector3.zero)
                {
                    return true;
                }
            }

            if (!warnedMissing)
            {
                warnedMissing = true;
                Debug.LogWarning("[SMAL] SmalRestSkeleton.Joints が空（SMAL のライセンスのため同梱していない）。SMAL FK を使わず keypoint の経路で姿勢を当てる。README の SMAL の節を参照。");
            }

            return false;
        }
    }

    // 関節 a -> b の区間（J[b] - J[a]）。
    public static Vector3 Seg(int a, int b)
    {
        return Joints[b] - Joints[a];
    }

    // 関節 a -> b の向き（正規化）。
    public static Vector3 Dir(int a, int b)
    {
        return Seg(a, b).normalized;
    }
}
