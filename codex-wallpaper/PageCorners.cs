using System;
using System.Runtime.InteropServices;
using System.Windows.Forms;

// Give the compositor a single outline for the entire page.
internal sealed class PageCorners {
    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr hwnd,int attribute,ref int value,int size);
    bool active,native;
    System.Drawing.Size lastSize;
    internal void Place(Form form) {
        if(!active) {
            var old=form.Region; form.Region=null; if(old!=null) old.Dispose();
            int round=2; // DWMWCP_ROUND
            native=DwmSetWindowAttribute(form.Handle,33,ref round,sizeof(int))==0;
            active=true;
        }
        if(!native && lastSize!=form.ClientSize) Skin.Clip(form,22);
        lastSize=form.ClientSize;
    }
    internal void Hide() {
        active=false; lastSize=System.Drawing.Size.Empty;
    }
}
