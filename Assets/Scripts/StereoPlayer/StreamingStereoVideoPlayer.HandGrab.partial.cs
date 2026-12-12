using System.Collections.Generic;
using UnityEngine;

// 掴んで回す（GrabRotate.partial.cs）の入力に、手（ハンドトラッキング）を足す（2026-12-12）。
//
// ユーザー（12-12、実験機でデモの準備中）「コントローラーと腕操作どっちもやってみたらできたけど，回転だけ手でできなかった」
// 「手でも回せるようにして」。
// 掴んで回す処理は 9 月にコントローラ用に書いた自前の処理で、Unity の XR 入力の「手に持つコントローラ」と
// そのトリガーだけを読んでいた（RuntimeXrRayPickReader.TryReadPointerPose）。手はそこに出てこない
// （Android の OpenXR 設定で Unity 側の手の入力は OFF。手は Meta の SDK 経由でだけ読まれる）。
// パネルのボタンが手で押せるのは、パネルが Interaction SDK の部品（CanvasWithInteractionRay の ISDK_RayCanvasInteraction）で
// 押されているからで、そちらは手とコントローラの両方に対応している。記録は Docs/tmp/hand_grab_20261212/README.md。
//
// 手はパネルを押しているのと同じ Interaction SDK の Hand（OVRInteractionComprehensive の中の OVRHands の左右）から読む:
//   - 指す向き: GetPointerPose（Interaction SDK の手のレイと同じ。パネルを指しているかの判定もこれで合う）
//   - 押下: 人差し指のつまみ（GetIndexFingerIsPinching）
//   - 回す量: 手首（GetRootPose）の向きの差。指す向きは揺れを抑えるため手首のひねりをあまり追わないので使わない
// どれも world の姿勢で返る（Hand.cs が TrackingToWorldTransformer で直す）ので、コントローラのような頭の姿勢からの直しは要らない。
// 掴む・離す・パネルを指しているときは掴まない・動画を止めて戻す・記録、の決まりはコントローラと同じ処理を通る。
public partial class StreamingStereoVideoPlayer
{
    [Header("Grab rotate with hand tracking (2026-12-12)")]
    // 手でも掴んで回せるようにする。コントローラのトリガーを引いているときはコントローラが優先。
    public bool enableHandGrabRotate = true;
    // つまみが外れても、この秒数のうちに戻れば「離した」にしない（手首をひねると指が隠れてつまみが一瞬外れる）。
    // 掴んでいる間だけでなく、パネルを押したつまみ（一度離すまで掴みに数えない）にも効かせる（12-12 の点検）。
    [Min(0f)] public float handGrabReleaseGraceSeconds = 0.15f;
    // 掴んでいる間に手を見失ったら、この秒数で離す（コントローラは 1 フレームの読み取り失敗で離さない作りのまま。
    // 手は視界の外へ出ると戻るまで見失うので、掴んだまま動画が止まり続けないようにする）。
    [Min(0f)] public float handGrabLostTimeoutSeconds = 0.5f;

    private const int GrabPointerOk = 0;
    private const int GrabPointerNone = 1;
    private const int GrabPointerNoWorldPose = 2;

    private struct GrabPointerSample
    {
        public Vector3 origin;          // world
        public Quaternion aimRotation;  // world。レイの向きは aimRotation * forward
        public Quaternion grabRotation; // world。掴んでいる間、この向きの差で対象を回す（コントローラ = aim、手 = 手首）
        public bool pressed;            // コントローラ = トリガー、手 = 人差し指のつまみ（手は外れても猶予の間 true）
        public bool pressedNow;         // このフレームで本当に押している（手は猶予を含まない。コントローラは pressed と同じ）
        public int handCode;            // RuntimeXrRayPickReader.HandLeft / HandRight
        public bool isHand;
    }

    // 掴んだ入力が手か（掴んでいる間はこの出どころだけを読む）。
    private bool grabRotateWithHand;
    private float handGrabLostSince = -1f;
    // 手ごとに、本当につまんでいた最後の時刻（添字は RuntimeXrRayPickReader の手の番号 0/1/2）。
    private readonly float[] handPinchLastSeenAt = { -999f, -999f, -999f };
    // このフレームを読む前の handPinchLastSeenAt。手の「押した瞬間」は、直前のつまみから猶予以上空いていないと数えない
    // （読み違い 1 フレームと見失いが重なって、つまんだままの手から押した瞬間が立つのを防ぐ。12-12 の 4 回目の点検）。
    private readonly float[] handPinchSeenBeforeFrame = { -999f, -999f, -999f };
    // 手が読めなかった理由（掴みを離した記録に出す）。
    private string handGrabLastMiss = "";

    // 掴んでいないときに押している入力の出どころ。押している間はこの出どころだけを読む。
    // 出どころが 2 つ以上（左右の手・左右のコントローラ）あると、押していた手が一瞬読めなくなった隙に
    // 押していない別の手が読まれて「離した」に見え、戻ってきた手がつまんだままでも「押した瞬間」になる
    // （12-12 の点検。コントローラ 2 本でも前から同じだった）。
    private bool grabPressSourceValid;
    private bool grabPressSourceIsHand;
    private int grabPressSourceHand;
    // 押している出どころが読めなくなっている（戻ったときに使う）。
    private bool grabPressSourceMissing;
    // 覚えた出どころを最後に読めたとき、本当に押していたか（猶予だけで押したままだったなら false）。
    private bool grabPressSourceLastReal;

    private readonly List<Oculus.Interaction.Input.Hand> handGrabSources = new List<Oculus.Interaction.Input.Hand>(4);
    private float handGrabSourcesRefreshedAt = -999f;
    private const float HandGrabSourcesRefreshSeconds = 2f;
    private bool loggedHandGrabSources;

    // 掴む入力を読む。掴んでいる間は掴んだ出どころ（コントローラか手、左右）だけ。
    // 掴んでいなくても押している出どころがあれば、離すまでそれだけ（RememberGrabPressSource）。
    // どちらでもないときは、トリガーを引いているコントローラ → つまんでいる手 → コントローラ → 手、の順。
    private int ReadGrabPointer(out GrabPointerSample sample)
    {
        System.Array.Copy(handPinchLastSeenAt, handPinchSeenBeforeFrame, handPinchLastSeenAt.Length);
        RefreshHandPinchTimes();

        if (grabRotateActive)
        {
            return ReadGrabPointerFrom(grabRotateWithHand, grabRotateHandCode, out sample);
        }

        if (grabPressSourceValid)
        {
            int held = ReadGrabPointerFrom(grabPressSourceIsHand, grabPressSourceHand, out sample);
            if (held != GrabPointerNone)
            {
                // 見失っていた手が戻った。戻った直後のつまみの読み違い 1 フレームで「離した」にしない
                // （掴んでいないときだけ。掴んでいる間に猶予を延ばすと、戻した手首でモデルが元の向きへ回ってしまう）。
                // 見失う前に本当につまんでいたときだけ（猶予だけで押したままだった手を、戻るたびに押したままにしない）。
                if (grabPressSourceMissing && grabPressSourceLastReal &&
                    grabPressSourceIsHand && IsValidHandCode(grabPressSourceHand))
                {
                    handPinchLastSeenAt[grabPressSourceHand] = Time.unscaledTime;
                    sample.pressed = true;
                }

                grabPressSourceMissing = false;

                // 押していた出どころを離した。そのとき別の出どころがもう押していたら、それに移る（押した瞬間にはしない）。
                // 移さないと、次のフレームで別の出どころの押しっぱなしが「押した瞬間」になる（12-12 の点検。
                // コントローラだけのときは全部のトリガーをまとめて見ていたので、そうならなかった）。
                if (held == GrabPointerOk && !sample.pressed &&
                    TryReadOtherPressedGrabPointer(grabPressSourceIsHand, grabPressSourceHand, out GrabPointerSample other))
                {
                    sample = other;
                }

                return held;
            }

            // 最後に読めたとき本当には押していなかった（つまみを離して猶予の間だった）なら、離したものとして忘れる。
            // 押したまま扱いにすると、もう片方の手やコントローラの最初の押下が飲まれる（12-12 の点検）。
            if (!grabPressSourceLastReal)
            {
                grabPressSourceValid = false;
                grabPressSourceMissing = false;
                return ReadAnyGrabPointer(out sample);
            }

            // 押したまま読めなくなった。ほかの出どころが押していなければ「読めない」を返し、呼び出し側で
            // 「一度離すまで数えない」にする。ほかの出どころが押していたらそちらへ移る（コントローラを持ち替えた等で
            // 元の出どころが戻らないときに、ずっと塞がないため）。移った押下も一度離すまでは数えない。
            grabPressSourceMissing = true;
            if (TryReadOtherPressedGrabPointer(grabPressSourceIsHand, grabPressSourceHand, out GrabPointerSample fromOther))
            {
                grabPressSourceValid = false;
                grabPressSourceMissing = false;
                sample = fromOther;
                return GrabPointerOk;
            }

            sample = default;
            return GrabPointerNone;
        }

        return ReadAnyGrabPointer(out sample);
    }

    // 掴んでいないときに押下を数えた出どころを覚える。押していなければ忘れる。
    private void RememberGrabPressSource(GrabPointerSample sample)
    {
        grabPressSourceValid = sample.pressed;
        grabPressSourceIsHand = sample.isHand;
        grabPressSourceHand = sample.handCode;
        grabPressSourceMissing = false;
        grabPressSourceLastReal = sample.pressedNow;
    }

    // 指定した出どころ以外で、押しているものがあれば返す（姿勢まで読めたものだけ。呼び出し側がレイに使う）。
    private bool TryReadOtherPressedGrabPointer(bool isHand, int handCode, out GrabPointerSample other)
    {
        int read = ReadAnyGrabPointer(out other);
        return read == GrabPointerOk && other.pressed && (other.isHand != isHand || other.handCode != handCode);
    }

    // 指定した出どころ以外で押しているものがあるか。押下と出どころだけを見る（コントローラは頭の姿勢が欠けていてもよい）。
    // 掴みの終わりと、頭の姿勢が欠けたフレームで、押しっぱなしの別の出どころを覚え直すのに使う。
    private bool TryFindOtherPressedSource(bool isHand, int handCode, out GrabPointerSample other)
    {
        int controller = ReadControllerGrabPointer(RuntimeXrRayPickReader.HandUnknown, out other);
        if (controller != GrabPointerNone && other.pressed && (other.isHand != isHand || other.handCode != handCode))
        {
            return true;
        }

        if (enableHandGrabRotate &&
            TryReadHandGrabPointer(RuntimeXrRayPickReader.HandUnknown, false, out other) &&
            other.pressed && (other.isHand != isHand || other.handCode != handCode))
        {
            return true;
        }

        other = default;
        return false;
    }

    // 読める手（保たれた姿勢でない・指す向きと手首が取れる）がつまんでいれば、その時刻を毎フレーム記録する。
    // 選ばれていない手の時刻が古いままだと、次に読まれた 1 フレームのつまみの読み違いが「押した瞬間」になる（12-12 の点検）。
    private void RefreshHandPinchTimes()
    {
        if (!enableHandGrabRotate)
        {
            return;
        }

        RefreshHandGrabSourcesIfNeeded();
        float now = Time.unscaledTime;
        for (int i = 0; i < handGrabSources.Count; i++)
        {
            Oculus.Interaction.Input.Hand hand = handGrabSources[i];
            if (hand == null || !hand.isActiveAndEnabled || !hand.IsTrackedDataValid ||
                hand.GetData().RootPoseOrigin == Oculus.Interaction.Input.PoseOrigin.SyntheticPose ||
                !hand.GetPointerPose(out _) || !hand.GetRootPose(out _) ||
                !hand.GetIndexFingerIsPinching())
            {
                continue;
            }

            int code = hand.Handedness == Oculus.Interaction.Input.Handedness.Left
                ? RuntimeXrRayPickReader.HandLeft
                : RuntimeXrRayPickReader.HandRight;
            handPinchLastSeenAt[code] = now;
        }
    }

    private static bool IsValidHandCode(int code)
    {
        return code == RuntimeXrRayPickReader.HandLeft || code == RuntimeXrRayPickReader.HandRight;
    }

    // 手の標本で、直前のつまみから猶予の時間が空いていない（＝つまみの途切れの続きで、新しい押下ではない）。
    private bool IsHandPinchContinuation(GrabPointerSample sample)
    {
        return sample.isHand && IsValidHandCode(sample.handCode) &&
               Time.unscaledTime - handPinchSeenBeforeFrame[sample.handCode] < handGrabReleaseGraceSeconds;
    }

    // 決まった出どころだけを読む。手は、SDK が前の姿勢を保って返しているフレームも「読めない」にする（TryReadHandGrabPointer）。
    private int ReadGrabPointerFrom(bool isHand, int handCode, out GrabPointerSample sample)
    {
        if (isHand)
        {
            return TryReadHandGrabPointer(handCode, true, out sample) ? GrabPointerOk : GrabPointerNone;
        }

        return ReadControllerGrabPointer(handCode, out sample);
    }

    private int ReadAnyGrabPointer(out GrabPointerSample sample)
    {
        int controller = ReadControllerGrabPointer(RuntimeXrRayPickReader.HandUnknown, out GrabPointerSample fromController);
        if (controller == GrabPointerOk && fromController.pressed)
        {
            sample = fromController;
            return GrabPointerOk;
        }

        GrabPointerSample fromHand = default;
        bool hasHand = enableHandGrabRotate &&
                       TryReadHandGrabPointer(RuntimeXrRayPickReader.HandUnknown, false, out fromHand);
        if (hasHand && fromHand.pressed)
        {
            sample = fromHand;
            return GrabPointerOk;
        }

        if (controller == GrabPointerOk)
        {
            sample = fromController;
            return GrabPointerOk;
        }

        if (hasHand)
        {
            sample = fromHand;
            return GrabPointerOk;
        }

        sample = fromController;
        return controller;
    }

    // 今までのコントローラの読み方（RuntimeXrRayPickReader と TryResolvePointerWorldPose）をそのまま包む。
    private int ReadControllerGrabPointer(int preferredHand, out GrabPointerSample sample)
    {
        sample = default;
        if (!RuntimeXrRayPickReader.TryReadPointerPose(
                xrInputDevices,
                preferredHand,
                out Vector3 pointerLocal,
                out Quaternion pointerLocalRotation,
                out bool triggerPressed,
                out int handCode))
        {
            return GrabPointerNone;
        }

        sample.pressed = triggerPressed;
        sample.pressedNow = triggerPressed;
        sample.handCode = handCode;
        sample.isHand = false;
        if (!TryResolvePointerWorldPose(pointerLocal, pointerLocalRotation, out Vector3 origin, out Quaternion rotation))
        {
            return GrabPointerNoWorldPose;
        }

        sample.origin = origin;
        sample.aimRotation = rotation;
        sample.grabRotation = rotation;
        return GrabPointerOk;
    }

    // 手を読む。preferredHand を指定したらその手だけ（つまんでいなくても返す）。
    // 指定しないときは、つまんでいる手を優先し、無ければ最初に追跡できている手を返す（pressed = false）。
    //
    // シーンの手は LastKnownGoodHand を通っていて、追跡が切れる・弱くなると最後の良い姿勢をつまみごと保ち、
    // 根の姿勢の出どころを SyntheticPose にして「追跡できている」と返す（LastKnownGoodHand.cs:39〜47）。
    // そのまま読むと、掴んだまま手を視界の外へ出しても「つまんだまま」が続き、見失ったら離す処理が効かない。
    // また保たれた手が「つまんでいる」と数えられ、もう片方の手で掴めない・保たれたレイで勝手に掴む（12-12 の点検）。
    //   - 保たれたフレームのつまみは、どの読み方でも押下に数えない。
    //   - rejectHeldPose: 保たれたフレームを「読めない」にする。掴んでいる間と、押したまま追っている間に使う。
    //
    // pressed は、つまみが外れても handGrabReleaseGraceSeconds の間は true のまま（手ごと）。
    private bool TryReadHandGrabPointer(int preferredHand, bool rejectHeldPose, out GrabPointerSample sample)
    {
        sample = default;
        RefreshHandGrabSourcesIfNeeded();

        bool hasAny = false;
        bool hasPressed = false;
        for (int i = 0; i < handGrabSources.Count; i++)
        {
            Oculus.Interaction.Input.Hand hand = handGrabSources[i];
            if (hand == null || !hand.isActiveAndEnabled)
            {
                continue;
            }

            int code = hand.Handedness == Oculus.Interaction.Input.Handedness.Left
                ? RuntimeXrRayPickReader.HandLeft
                : RuntimeXrRayPickReader.HandRight;
            if (preferredHand != RuntimeXrRayPickReader.HandUnknown && code != preferredHand)
            {
                continue;
            }

            if (!hand.IsTrackedDataValid)
            {
                handGrabLastMiss = "追跡が切れた";
                continue;
            }

            bool heldPose = hand.GetData().RootPoseOrigin == Oculus.Interaction.Input.PoseOrigin.SyntheticPose;
            if (rejectHeldPose && heldPose)
            {
                handGrabLastMiss = "追跡が弱い（SDK が前の姿勢を保っている）";
                continue;
            }

            // 指す向きは、掌を顔に向けたときなども取れなくなる（つまみの値も当てにならない状態）。
            if (!hand.GetPointerPose(out Pose aim))
            {
                handGrabLastMiss = "指す向きが取れない";
                continue;
            }

            if (!hand.GetRootPose(out Pose wrist))
            {
                handGrabLastMiss = "手首が取れない";
                continue;
            }

            float now = Time.unscaledTime;
            bool pinching = !heldPose && hand.GetIndexFingerIsPinching();
            if (pinching)
            {
                handPinchLastSeenAt[code] = now;
            }

            GrabPointerSample s = new GrabPointerSample
            {
                origin = aim.position,
                aimRotation = aim.rotation,
                grabRotation = wrist.rotation,
                pressed = pinching || now - handPinchLastSeenAt[code] < handGrabReleaseGraceSeconds,
                pressedNow = pinching,
                handCode = code,
                isHand = true,
            };

            if (preferredHand != RuntimeXrRayPickReader.HandUnknown)
            {
                sample = s;
                return true;
            }

            // 左右とも見て（つまみの時刻を両手とも更新するため）、つまんでいる手 → 最初に読めた手、の順で返す。
            if (!hasAny || (s.pressed && !hasPressed))
            {
                sample = s;
                hasAny = true;
                hasPressed = s.pressed;
            }
        }

        return hasAny;
    }

    // シーンの Hand（Interaction SDK）を集める。見た目用の SyntheticHand・フィルタなど Hand の派生は除き、
    // 生の手（OVRHands の左右）だけを使う。コントローラで動かす手（OVRControllerDrivenHands）は今のリグに無いが、
    // 入っていたらトリガーがつまみとして二重に数えられるので除く。
    // 試行ごとにシーンを読み直すので、壊れた参照があるか空なら、2 秒に 1 回まで探し直す。
    private void RefreshHandGrabSourcesIfNeeded()
    {
        bool stale = handGrabSources.Count == 0;
        for (int i = 0; i < handGrabSources.Count && !stale; i++)
        {
            if (handGrabSources[i] == null)
            {
                stale = true;
            }
        }

        if (!stale || Time.unscaledTime - handGrabSourcesRefreshedAt < HandGrabSourcesRefreshSeconds)
        {
            return;
        }

        handGrabSourcesRefreshedAt = Time.unscaledTime;
        handGrabSources.Clear();
        Oculus.Interaction.Input.Hand[] found = FindObjectsByType<Oculus.Interaction.Input.Hand>(
            FindObjectsInactive.Exclude, FindObjectsSortMode.None);
        for (int i = 0; i < found.Length; i++)
        {
            Oculus.Interaction.Input.Hand hand = found[i];
            if (hand == null || hand.GetType() != typeof(Oculus.Interaction.Input.Hand) || IsUnderControllerDrivenHands(hand.transform))
            {
                continue;
            }

            handGrabSources.Add(hand);
        }

        if (!loggedHandGrabSources || handGrabSources.Count > 0)
        {
            loggedHandGrabSources = true;
            System.Text.StringBuilder names = new System.Text.StringBuilder();
            for (int i = 0; i < handGrabSources.Count; i++)
            {
                names.Append(i == 0 ? "" : ", ").Append(handGrabSources[i].name).Append('(').Append(handGrabSources[i].Handedness).Append(')');
            }

            Debug.Log($"[GRAB] 手の入力 {handGrabSources.Count} 個: {names}");
        }
    }

    private static bool IsUnderControllerDrivenHands(Transform t)
    {
        for (; t != null; t = t.parent)
        {
            if (t.name.IndexOf("ControllerDriven", System.StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return true;
            }
        }

        return false;
    }
}
