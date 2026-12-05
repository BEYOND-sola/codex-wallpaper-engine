using System;
using System.Runtime.InteropServices;

// Use physical monitor bounds even when called from a DPI-virtualized installer.
public struct DisplayProfile {
    [StructLayout(LayoutKind.Sequential)]
    struct Rect { public int Left,Top,Right,Bottom; }
    [StructLayout(LayoutKind.Sequential)]
    struct MonitorInfo { public int Size; public Rect Screen,Work; public uint Flags; }
    [DllImport("user32")] static extern IntPtr MonitorFromWindow(IntPtr hwnd,uint fallback);
    [DllImport("user32",EntryPoint="GetMonitorInfoW")] static extern bool GetMonitorInfo(IntPtr handle,ref MonitorInfo info);
    [DllImport("user32")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
    [DllImport("user32")] static extern IntPtr GetForegroundWindow();
    public readonly int Width,Height;
    public DisplayProfile(int width,int height) { Width=width; Height=height; }
    public int Tier {
        get { int edge=Math.Min(Width,Height); return edge>=1800?2160:edge>=1260?1440:1080; }
    }
    public string Label { get { return Tier==2160?"4K":Tier==1440?"2K":"1080p"; } }
    public string Recommendation { get { return String.Format("{0} × {1} · 推荐使用 {2} 图标",Width,Height,Label); } }
    public static DisplayProfile Read(IntPtr window) {
        IntPtr previous=IntPtr.Zero;
        try {
            try { previous=SetThreadDpiAwarenessContext(new IntPtr(-4)); } catch(EntryPointNotFoundException) {}
            if(window==IntPtr.Zero) window=GetForegroundWindow();
            var info=new MonitorInfo {Size=Marshal.SizeOf(typeof(MonitorInfo))};
            if(!GetMonitorInfo(MonitorFromWindow(window,2),ref info))
                throw new System.ComponentModel.Win32Exception();
            return new DisplayProfile(info.Screen.Right-info.Screen.Left,info.Screen.Bottom-info.Screen.Top);
        } finally { if(previous!=IntPtr.Zero) SetThreadDpiAwarenessContext(previous); }
    }
}
