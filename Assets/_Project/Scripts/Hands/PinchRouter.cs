using CardboardXR.Interaction;
using CardboardXR.Stereo;
using UnityEngine;
using UnityEngine.UI;

namespace CardboardXR.Hands
{
    public enum PinchSource
    {
        Hand,
        Camera,
    }

    public enum PinchRoute
    {
        Settings,
        Button,
        Demo,
        Grab,
        Click,
        Ignored,
    }

    public interface IPinchHandler
    {
        bool TryBeginPinch(GameObject gazeTarget, PinchSource source);
        void EndPinch();
    }

    public static class PinchRouter
    {
        // Tightened from 0.35s -> 0.24s so deliberate double-taps register cleanly while
        // still suppressing single-pinch bounce duplicates.
        public const float k_ClickLockoutSeconds = 0.24f;

        static IPinchHandler s_Claimed;
        static float s_LastClick = float.NegativeInfinity;

        public static IPinchHandler Handler { get; set; }

        public static PinchRoute Order(bool settingsButton, bool settingsOpen, bool onButton, System.Func<bool> demoTakes,
            bool canGrab, bool onHandOnlyObject, bool lockedOut = false)
        {
            if (settingsButton && !lockedOut)
                return PinchRoute.Settings;
            if (onButton)
                return lockedOut ? PinchRoute.Ignored : PinchRoute.Button;
            if (!settingsOpen && demoTakes != null && demoTakes())
                return PinchRoute.Demo;
            if (canGrab)
                return PinchRoute.Grab;
            if (onHandOnlyObject || lockedOut)
                return PinchRoute.Ignored;
            return PinchRoute.Click;
        }

        public static PinchRoute Begin(PinchSource source, GazePointer gaze, bool canGrab)
        {
            End();
            var target = gaze.Target;
            var handler = Handler;
            var now = Time.unscaledTime;
            var lockedOut = now - s_LastClick < k_ClickLockoutSeconds;
            var route = Order(!lockedOut && SettingsSummoner.TryConsumePinch(), SettingsSummoner.IsPanelOpen, IsButton(target),
                handler != null ? () => handler.TryBeginPinch(target, source) : null,
                canGrab, source == PinchSource.Hand && target != null && target.GetComponentInParent<PlacedObject>() != null, lockedOut);
            if (route is PinchRoute.Settings or PinchRoute.Button or PinchRoute.Click)
                s_LastClick = now;
            var name = target != null ? target.name : "nothing";
            switch (route)
            {
                case PinchRoute.Button:
                case PinchRoute.Click:
                    Debug.Log($"[Pinch] {source} pinch: clicking {name}");
                    gaze.TriggerDown();
                    gaze.TriggerUp();
                    break;
                case PinchRoute.Demo:
                    s_Claimed = handler;
                    break;
                case PinchRoute.Ignored when lockedOut:
                    Debug.Log($"[Pinch] {source} pinch {(now - s_LastClick) * 1000f:F0} ms after the last click: taken as the same pinch, ignored");
                    break;
                case PinchRoute.Ignored:
                    Debug.Log($"[Pinch] {source} pinch with the gaze on {name} but the hand's ray elsewhere; " +
                              "placed objects are taken by hand, so this did nothing");
                    break;
            }
            return route;
        }

        public static void End()
        {
            var claimed = s_Claimed;
            s_Claimed = null;
            claimed?.EndPinch();
        }

        public static void Clear()
        {
            End();
            Handler = null;
        }

        public static bool IsButton(GameObject target) =>
            target != null && target.GetComponentInParent<Selectable>() != null;
    }
}
