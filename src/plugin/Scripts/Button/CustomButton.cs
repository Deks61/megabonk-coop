using System;
using Il2CppInterop.Runtime.Attributes;

namespace OmniBonk.Scripts.Button
{
    /// <summary>Uses a System.Action: Unity Actions are broken under BepInEx IL2CPP.</summary>
    public class CustomButton : MyButtonNormal
    {
        private Action onClickAction;
        private Action onStartHover;
        private Action onEndHover;
        private Action onHoverEnterListener;
        private Action onHoverExitListener;
        private bool overrideStartHover;
        private bool overrideEndHover;

        public void SetOnClickAction(Action action)
        {
            onClickAction = action;
        }

        public void OverrideStartHoverAction(Action action)
        {
            onStartHover = action;
            overrideStartHover = true;
        }

        public void OverrideEndHoverAction(Action action)
        {
            onEndHover = action;
            overrideEndHover = true;
        }

        /// <summary>Optional listener invoked alongside normal hover visuals without replacing them.</summary>
        [HideFromIl2Cpp]
        public void SetHoverListeners(Action onEnter, Action onExit)
        {
            onHoverEnterListener = onEnter;
            onHoverExitListener = onExit;
        }

        public override void OnClick()
        {
            onClickAction?.Invoke();
        }

        public override void StartHover()
        {
            if (overrideStartHover)
            {
                onStartHover?.Invoke();
            }
            else if (background != null)
            {
                background.color = hoverColor;
            }

            onHoverEnterListener?.Invoke();
        }

        public override void StopHover()
        {
            if (overrideEndHover)
            {
                onEndHover?.Invoke();
            }
            else if (background != null)
            {
                background.color = defaultColor;
            }

            onHoverExitListener?.Invoke();
        }
    }
}
