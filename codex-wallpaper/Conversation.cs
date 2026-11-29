using System;
using System.Drawing;
using System.Windows.Automation;

// Return the best available content bounds for the menu. Playback always uses the native client area.
internal static class Conversation {
    public static Rectangle Find(IntPtr host) {
        var client=Native.ClientBounds(host);
        var root=AutomationElement.FromHandle(host);
        var groups=new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Group);
        var names=new OrCondition(
            new PropertyCondition(AutomationElement.NameProperty,"对话"),
            new PropertyCondition(AutomationElement.NameProperty,"Conversation"),
            new PropertyCondition(AutomationElement.NameProperty,"Transcript"));
        foreach(AutomationElement item in root.FindAll(TreeScope.Descendants,new AndCondition(groups,names))) {
            if(item.Current.ClassName.Contains("thread-scroll-container")) {
                var bounds=Rectangle.Intersect(client,Bounds(item.Current.BoundingRectangle));
                if(!bounds.IsEmpty) return bounds;
            }
        }

        Rectangle page=Rectangle.Empty, sidebar=Rectangle.Empty, header=Rectangle.Empty;
        var cache=new CacheRequest();
        cache.Add(AutomationElement.ClassNameProperty);
        cache.Add(AutomationElement.BoundingRectangleProperty);
        using(cache.Activate()) {
            foreach(AutomationElement item in root.FindAll(TreeScope.Descendants,groups)) {
                var cls=item.Cached.ClassName;
                var r=Rectangle.Intersect(client,Bounds(item.Cached.BoundingRectangle));
                if(r.Width<=0 || r.Height<=0) continue;
                if(cls.Contains("thread-scroll-container")) return r;
                if(cls.Contains("--thread-floating-content-top-inset") && r.Height>100) page=r;
                if(cls.Contains("app-shell-left-panel")) sidebar=r;
                if(cls.Contains("--app-shell-page-header-offset") && r.Height<client.Height/3) header=r;
            }
        }
        if(page.IsEmpty) page=client;
        int left=page.Left, top=page.Top;
        if(!sidebar.IsEmpty && sidebar.Right<page.Right) left=Math.Max(left,sidebar.Right);
        if(!header.IsEmpty && header.Bottom<page.Bottom) top=Math.Max(top,header.Bottom);
        return Rectangle.FromLTRB(left,top,page.Right,page.Bottom);
    }
    static Rectangle Bounds(System.Windows.Rect r) {
        return r.IsEmpty ? Rectangle.Empty : Rectangle.FromLTRB((int)Math.Ceiling(r.Left),(int)Math.Ceiling(r.Top),(int)Math.Floor(r.Right),(int)Math.Floor(r.Bottom));
    }
}
