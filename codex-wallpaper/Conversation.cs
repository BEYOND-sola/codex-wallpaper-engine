using System;
using System.Drawing;
using System.Windows.Automation;

// Return the best available content bounds for the menu. Playback always uses the native client area.
internal static class Conversation {
    public static Rectangle Find(IntPtr host,bool checkContent,out bool ready) {
        ready=false;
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
                if(bounds.Width>0 && bounds.Height>0) {
                    ready=checkContent && ContentVisible(item,bounds,true);
                    return bounds;
                }
            }
        }

        Rectangle page=Rectangle.Empty, sidebar=Rectangle.Empty, header=Rectangle.Empty;
        AutomationElement pageElement=null;
        var cache=new CacheRequest();
        cache.Add(AutomationElement.ClassNameProperty);
        cache.Add(AutomationElement.BoundingRectangleProperty);
        using(cache.Activate()) {
            foreach(AutomationElement item in root.FindAll(TreeScope.Descendants,groups)) {
                var cls=item.Cached.ClassName;
                var r=Rectangle.Intersect(client,Bounds(item.Cached.BoundingRectangle));
                if(r.Width<=0 || r.Height<=0) continue;
                if(cls.Contains("thread-scroll-container")) {
                    ready=checkContent && ContentVisible(item,r,true); return r;
                }
                if(cls.Contains("--thread-floating-content-top-inset") && r.Height>100) {page=r;pageElement=item;}
                if(cls.Contains("app-shell-left-panel")) sidebar=r;
                if(cls.Contains("--app-shell-page-header-offset") && r.Height<client.Height/3) header=r;
            }
        }

        if(page.IsEmpty) page=client;
        int left=page.Left, top=page.Top;
        if(!sidebar.IsEmpty && sidebar.Right<page.Right) left=Math.Max(left,sidebar.Right);
        if(!header.IsEmpty && header.Bottom<page.Bottom) top=Math.Max(top,header.Bottom);
        var content=Rectangle.FromLTRB(left,top,page.Right,page.Bottom);
        ready=checkContent && pageElement!=null && ContentVisible(pageElement,content,false);
        return content;
    }

    static bool ContentVisible(AutomationElement area,Rectangle bounds,bool transcript) {
        // Restrict the search to the real page, below its toolbar. Read-only restored
        // pages may expose navigation targets instead of the chat composer.
        var edits=new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Edit);
        Condition controls=transcript ? (Condition)edits : new OrCondition(edits,
            new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.TabItem),
            new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.ListItem),
            new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Hyperlink),
            new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Button));
        var visible=new AndCondition(controls,
            new PropertyCondition(AutomationElement.IsOffscreenProperty,false),
            new PropertyCondition(AutomationElement.IsEnabledProperty,true));
        foreach(AutomationElement e in area.FindAll(TreeScope.Descendants,visible)) {
            var c=e.Current;
            if(c.ControlType==ControlType.Edit) {
                if(!c.ClassName.Contains("ProseMirror")) continue;
            } else if(string.IsNullOrWhiteSpace(c.Name)) continue;
            var r=Bounds(c.BoundingRectangle);
            if(r.Width>=12 && r.Height>=12 && bounds.Contains(r.Left+r.Width/2,r.Top+r.Height/2)) return true;
        }
        return false;
    }
    static Rectangle Bounds(System.Windows.Rect r) {
        return r.IsEmpty ? Rectangle.Empty : Rectangle.FromLTRB((int)Math.Ceiling(r.Left),(int)Math.Ceiling(r.Top),(int)Math.Floor(r.Right),(int)Math.Floor(r.Bottom));
    }
}


