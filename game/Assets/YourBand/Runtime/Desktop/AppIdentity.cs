using System.Runtime.InteropServices;
using UnityEngine;

namespace YourBand.Runtime.Desktop
{
    /// <summary>
    /// The game's own Windows app identity (AppUserModelID), set as the first thing the game's code does. Without one,
    /// a game started from a shortcut (.lnk) can hang before its window opens: Unity loads Windows' Game Bar component
    /// at start, which asks Windows which app is running; for a process started from a shortcut Windows works that out
    /// from the shortcut, and on some computers that call never returns (found 2026-11-28, Windows 11: the main thread
    /// waits in Windows.Gaming.UI.GameBar -> appresolver -> windows.storage -> an RPC call). With the identity set first,
    /// Windows has its answer and does not look at the shortcut. In a built Windows game only.
    /// </summary>
    public static class AppIdentity
    {
        public const string Id = "YourBand.Game";

#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        static extern int SetCurrentProcessExplicitAppUserModelID(string appId);

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void Set()
        {
            var result = SetCurrentProcessExplicitAppUserModelID(Id);
            if (result != 0)
                Debug.LogWarning($"YourBand: could not set the app identity (0x{result:X8})");
        }
#endif
    }
}
