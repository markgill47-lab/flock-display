using System.Runtime.InteropServices;
using UnityEngine;

namespace FlockDisplay
{
    /// <summary>Keeps the display and the system awake on Windows while the player runs.</summary>
    public static class SleepGuard
    {
#if UNITY_STANDALONE_WIN
        const uint ES_CONTINUOUS = 0x80000000;
        const uint ES_SYSTEM_REQUIRED = 0x00000001;
        const uint ES_DISPLAY_REQUIRED = 0x00000002;

        [DllImport("kernel32.dll")]
        static extern uint SetThreadExecutionState(uint esFlags);
#endif

        /// <summary>Call from the main thread. The state lasts until Release or until the thread exits.</summary>
        public static void Acquire()
        {
#if UNITY_STANDALONE_WIN
            if (Application.isEditor) return;
            if (SetThreadExecutionState(ES_CONTINUOUS | ES_SYSTEM_REQUIRED | ES_DISPLAY_REQUIRED) == 0)
                Debug.LogWarning("Flock Display: SetThreadExecutionState failed.");
#endif
        }

        public static void Release()
        {
#if UNITY_STANDALONE_WIN
            if (Application.isEditor) return;
            SetThreadExecutionState(ES_CONTINUOUS);
#endif
        }
    }
}
