using System;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

internal static class Native {
    [StructLayout(LayoutKind.Sequential)] internal struct Rect { public int Left, Top, Right, Bottom; }
    [DllImport("user32")] internal static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32")] internal static extern IntPtr GetForegroundWindow();
    [DllImport("user32")] internal static extern bool GetClientRect(IntPtr h, out Rect r);
    [DllImport("user32")] internal static extern bool ClientToScreen(IntPtr h, ref Point p);
    [DllImport("user32")] internal static extern bool IsIconic(IntPtr h);
    [DllImport("user32")] internal static extern bool IsWindow(IntPtr h);
    [DllImport("user32")] internal static extern uint GetWindowThreadProcessId(IntPtr h, out int pid);
    [DllImport("user32", CharSet=CharSet.Unicode)] internal static extern IntPtr FindWindow(string cls,string name);
    [DllImport("user32")] static extern int GetWindowLong(IntPtr h,int index);
    [DllImport("user32")] static extern int SetWindowLong(IntPtr h,int index,int value);
    [DllImport("user32")] static extern bool SetLayeredWindowAttributes(IntPtr h,int key,byte alpha,int flags);
    [DllImport("user32")] internal static extern bool SetWindowPos(IntPtr h,IntPtr after,int x,int y,int w,int height,int flags);
    [DllImport("user32")] internal static extern bool ShowWindow(IntPtr h,int mode);
    [DllImport("user32")] internal static extern bool SetProcessDpiAwarenessContext(IntPtr context);
    internal delegate void WinEvent(IntPtr hook,uint evt,IntPtr hwnd,int obj,int child,uint thread,uint time);
    [DllImport("user32")] internal static extern IntPtr SetWinEventHook(uint min,uint max,IntPtr module,WinEvent callback,uint pid,uint thread,uint flags);
    [DllImport("user32")] internal static extern bool UnhookWinEvent(IntPtr hook);
    [DllImport("user32")] static extern short GetAsyncKeyState(int key);
    internal static bool EscapeDown() { return GetAsyncKeyState(0x1B)<0; }
    internal static void MakeOverlay(IntPtr hwnd) {
        const int style = 0x80000 | 0x20 | 0x8000000 | 0x80; // layered, click-through, no activation, tool window
        int old = GetWindowLong(hwnd,-20);
        if ((old & style) != style) SetWindowLong(hwnd,-20,(old | style) & ~0x40000);
    }
    [DllImport("user32")] static extern bool GetLayeredWindowAttributes(IntPtr hwnd,out uint key,out byte alpha,out uint flags);
    internal static bool HasOpacity(IntPtr hwnd,int percent) {
        uint key,flags; byte alpha;
        return GetLayeredWindowAttributes(hwnd,out key,out alpha,out flags) && (flags&2)!=0 && alpha==percent*255/100;
    }
    internal static void Blend(IntPtr hwnd,int percent) {
        MakeOverlay(hwnd);
        SetLayeredWindowAttributes(hwnd,0,(byte)(percent * 255 / 100),2);
    }
    [DllImport("user32")] static extern bool GetWindowRect(IntPtr h, out Rect r);
    internal static bool PageIsUncovered(IntPtr page,Rectangle bounds) {
        if(!SystemInformation.VirtualScreen.Contains(bounds)) return false;
        // Skip the snapshot if another visible window could be in the captured area.
        for(var other=GetWindow(page,3);other!=IntPtr.Zero;other=GetWindow(other,3)) {
            Rect r;
            if(IsDisplayed(other) && GetWindowRect(other,out r) &&
                bounds.IntersectsWith(Rectangle.FromLTRB(r.Left,r.Top,r.Right,r.Bottom))) return false;
        }
        return true;
    }
    internal static bool NeedsPlacement(IntPtr window, Rectangle bounds) {
        Rect r;
        return !GetWindowRect(window,out r) || r.Left!=bounds.Left || r.Top!=bounds.Top ||
            r.Right!=bounds.Right || r.Bottom!=bounds.Bottom;
    }
    internal static bool NeedsAlignment(IntPtr h, Rectangle bounds) {
        Rect r;
        return !GetWindowRect(h,out r) || r.Left!=bounds.Left || r.Top!=bounds.Top ||
            r.Right!=bounds.Right || r.Bottom!=bounds.Bottom || (GetWindowLong(h,-16) & 0xc40000)!=0;
    }
    [DllImport("user32")] internal static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32")] static extern IntPtr GetWindow(IntPtr h,uint command);
    [DllImport("user32",EntryPoint="SetWindowLongPtrW")] static extern IntPtr SetWindowLongPtr(IntPtr h,int index,IntPtr value);
    internal static void AttachPlaybackWindow(IntPtr playback,IntPtr chat) {
        // Native ownership keeps playback above the chat during activation, between timer ticks.
        const int GWLP_HWNDPARENT=-8;
        if(GetWindow(playback,4)==chat) return;
        if(IntPtr.Size==8) SetWindowLongPtr(playback,GWLP_HWNDPARENT,chat);
        else SetWindowLong(playback,GWLP_HWNDPARENT,chat.ToInt32());
    }
    [DllImport("dwmapi")] static extern int DwmGetWindowAttribute(IntPtr h,int attribute,out int result,int size);
    internal static bool IsDisplayed(IntPtr h) {
        int cloaked;
        return h!=IntPtr.Zero && IsWindowVisible(h) && !IsIconic(h) &&
            (DwmGetWindowAttribute(h,14,out cloaked,4)!=0 || cloaked==0);
    }
    // Keep the two overlays immediately above the chat in its ordinary window band.
    internal static void StackAbove(IntPtr overlay,IntPtr anchor) {
        const int preserve=0x213; // keep size, position, activation and owner order
        if((GetWindowLong(overlay,-20)&8)!=0 && (GetWindowLong(anchor,-20)&8)==0)
            SetWindowPos(overlay,new IntPtr(-2),0,0,0,0,preserve);
        var previous=GetWindow(anchor,3); // GW_HWNDPREV
        if(previous==overlay) return;
        if(previous!=IntPtr.Zero && (GetWindowLong(previous,-20)&8)!=0 && (GetWindowLong(anchor,-20)&8)==0)
            previous=IntPtr.Zero;
        SetWindowPos(overlay,previous,0,0,0,0,preserve);
    }
    internal static void Align(IntPtr h,Rectangle b) {
        int style=GetWindowLong(h,-16);
        if((style & 0xc40000)!=0) SetWindowLong(h,-16,style & ~0xc40000);
        SetWindowPos(h,IntPtr.Zero,b.X,b.Y,b.Width,b.Height,0x74);
    }
    [DllImport("user32", CharSet=CharSet.Unicode)]
    static extern IntPtr FindWindowEx(IntPtr parent,IntPtr after,string cls,string name);
    internal static bool AlignRenderer(IntPtr playback,bool requireScene) {
        var surface=FindWindowEx(playback,IntPtr.Zero,"WPEDesktopDX11Window",null);
        if(surface==IntPtr.Zero) return !requireScene;
        // WE may create or reposition its DX11 child after the staged pop-out has moved.
        var client=ClientBounds(playback);
        if(client.Width<=0 || client.Height<=0) return false;
        if(NeedsPlacement(surface,client) || !IsWindowVisible(surface)) {
            // Child positions are in parent-client coordinates. Queue the repair on WE's UI thread.
            SetWindowPos(surface,IntPtr.Zero,0,0,client.Width,client.Height,0x4054);
            return false;
        }
        return true;
    }
    internal static Rectangle ClientBounds(IntPtr hwnd) {
        Rect r; Point p = Point.Empty;
        if (!GetClientRect(hwnd,out r) || !ClientToScreen(hwnd,ref p)) return Rectangle.Empty;
        return new Rectangle(p.X,p.Y,r.Right,r.Bottom);
    }
    delegate bool EnumWindow(IntPtr hwnd,IntPtr data);
    [DllImport("user32")] static extern bool EnumWindows(EnumWindow callback,IntPtr data);
    internal static IntPtr FindCodexWindow() {
        IntPtr found=IntPtr.Zero;
        EnumWindows(delegate(IntPtr hwnd,IntPtr data) {
            if(IsWindowVisible(hwnd) && (IsIconic(hwnd) || ClientBounds(hwnd).Width>=320) && IsCodex(hwnd)) found=hwnd;
            return found==IntPtr.Zero;
        },IntPtr.Zero);
        return found;
    }
    internal static bool IsCodex(IntPtr h) {
        // The transparent voice/notification tool window shares the desktop process.
        if(h==IntPtr.Zero || (GetWindowLong(h,-20) & 0x80)!=0) return false;
        int id;
        GetWindowThreadProcessId(h,out id);
        try {
            using(var p = Process.GetProcessById(id)) {
                if (p.ProcessName.Equals("Codex",StringComparison.OrdinalIgnoreCase)) return p.MainWindowHandle == h;
                return p.ProcessName == "ChatGPT" && p.MainModule.FileName.IndexOf(@"\OpenAI.Codex_",StringComparison.OrdinalIgnoreCase)>=0;
            }
        } catch (Exception) { return false; }
    }
}










