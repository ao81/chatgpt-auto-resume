using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;

namespace ChatGPTAutoResume
{
    internal static class NativeMethods
    {
        public const ushort VkControl = 0x11;
        public const ushort VkReturn = 0x0D;
        public const ushort VkV = 0x56;

        public const uint EsContinuous = 0x80000000;
        public const uint EsSystemRequired = 0x00000001;
        public const uint EsDisplayRequired = 0x00000002;

        private const int SwRestore = 9;
        private const int GwlExStyle = -20;
        private const int WsExToolWindow = 0x00000080;
        private const uint GwOwner = 4;
        private const uint InputMouse = 0;
        private const uint InputKeyboard = 1;
        private const uint KeyUp = 0x0002;
        private const uint ProcessQueryLimitedInformation = 0x1000;

        public delegate bool EnumWindowsProc(IntPtr window, IntPtr parameter);

        [DllImport("user32.dll")]
        public static extern bool EnumWindows(EnumWindowsProc callback, IntPtr parameter);

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);

        [DllImport("user32.dll")]
        public static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        public static extern bool IsIconic(IntPtr window);

        [DllImport("kernel32.dll")]
        public static extern uint SetThreadExecutionState(uint flags);

        [DllImport("kernel32.dll")]
        private static extern IntPtr OpenProcess(uint access, bool inherit, uint processId);

        [DllImport("kernel32.dll")]
        private static extern bool CloseHandle(IntPtr handle);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        private static extern bool QueryFullProcessImageName(IntPtr process, uint flags, StringBuilder path, ref uint size);

        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr window);

        [DllImport("user32.dll")]
        private static extern bool ShowWindow(IntPtr window, int command);

        [DllImport("user32.dll")]
        private static extern bool IsWindowVisible(IntPtr window);

        [DllImport("user32.dll")]
        private static extern IntPtr GetWindow(IntPtr window, uint command);

        [DllImport("user32.dll")]
        private static extern int GetWindowLong(IntPtr window, int index);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetWindowText(IntPtr window, StringBuilder text, int maxCount);

        [DllImport("user32.dll")]
        private static extern bool GetLastInputInfo(ref LastInputInfo info);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern uint SendInput(uint count, Input[] inputs, int size);

        /// <summary>タスクバーに出る通常のウィンドウか。</summary>
        public static bool IsMainWindow(IntPtr window) =>
            IsWindowVisible(window)
            && GetWindow(window, GwOwner) == IntPtr.Zero
            && (GetWindowLong(window, GwlExStyle) & WsExToolWindow) == 0
            && GetWindowText(window, new StringBuilder(8), 8) > 0;

        /// <summary>ウィンドウを開いているプログラムのパス。取得できなければ空。</summary>
        public static string GetProgramPath(IntPtr window)
        {
            GetWindowThreadProcessId(window, out var id);
            var process = OpenProcess(ProcessQueryLimitedInformation, false, id);
            if (process == IntPtr.Zero)
            {
                return string.Empty;
            }

            try
            {
                var path = new StringBuilder(1024);
                var size = (uint)path.Capacity;
                return QueryFullProcessImageName(process, 0, path, ref size) ? path.ToString() : string.Empty;
            }
            finally
            {
                CloseHandle(process);
            }
        }

        public static void Restore(IntPtr window) => ShowWindow(window, SwRestore);

        public static void BringToFront(IntPtr window)
        {
            // 直前に入力したプログラムだけが前面を切り替えられるため、何も動かさない入力を1つ送る。
            SendInput(1, new[] { new Input { Type = InputMouse } }, Marshal.SizeOf(typeof(Input)));
            SetForegroundWindow(window);
        }

        /// <summary>キーを順に押し、逆順に離す。</summary>
        public static void PressKeys(params ushort[] keys)
        {
            var inputs = new Input[keys.Length * 2];
            for (var i = 0; i < keys.Length; i++)
            {
                inputs[i] = Key(keys[i], 0);
                inputs[inputs.Length - 1 - i] = Key(keys[i], KeyUp);
            }

            if (SendInput((uint)inputs.Length, inputs, Marshal.SizeOf(typeof(Input))) != inputs.Length)
            {
                throw new Win32Exception();
            }
        }

        /// <summary>最後のキー操作やマウス操作からの経過時間。</summary>
        public static TimeSpan GetIdleTime()
        {
            var info = new LastInputInfo { Size = (uint)Marshal.SizeOf(typeof(LastInputInfo)) };
            return GetLastInputInfo(ref info)
                ? TimeSpan.FromMilliseconds(unchecked((uint)Environment.TickCount - info.Time))
                : TimeSpan.MaxValue;
        }

        private static Input Key(ushort key, uint flags) =>
            new Input { Type = InputKeyboard, Data = new InputUnion { Keyboard = new KeyboardInput { Key = key, Flags = flags } } };

        [StructLayout(LayoutKind.Sequential)]
        private struct LastInputInfo
        {
            public uint Size;
            public uint Time;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct Input
        {
            public uint Type;
            public InputUnion Data;
        }

        [StructLayout(LayoutKind.Explicit)]
        private struct InputUnion
        {
            [FieldOffset(0)]
            public MouseInput Mouse;

            [FieldOffset(0)]
            public KeyboardInput Keyboard;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MouseInput
        {
            public int X;
            public int Y;
            public uint Data;
            public uint Flags;
            public uint Time;
            public IntPtr ExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct KeyboardInput
        {
            public ushort Key;
            public ushort Scan;
            public uint Flags;
            public uint Time;
            public IntPtr ExtraInfo;
        }
    }
}
