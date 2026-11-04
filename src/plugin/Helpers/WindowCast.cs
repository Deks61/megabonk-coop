namespace OmniBonk.Helpers
{
    /// <summary>
    /// <c>as</c> alone tests the cached Il2CppInterop wrapper, often a plain <c>Window</c>; <c>GetComponent</c>
    /// resolves the type natively (<c>TryCast</c> is not exposed here).
    /// </summary>
    internal static class WindowCast
    {
        internal static CharacterMenu AsCharacterMenu(Window window)
        {
            if (window == null)
            {
                return null;
            }

            return window as CharacterMenu ?? window.GetComponent<CharacterMenu>();
        }
    }
}
