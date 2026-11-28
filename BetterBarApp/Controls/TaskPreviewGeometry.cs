using System.Drawing;

namespace BetterBarApp.Controls;

internal static class TaskPreviewGeometry
{
    internal static Rectangle Fit(Rectangle target,int sourceWidth,int sourceHeight)
    {
        if(target.Width<=0 || target.Height<=0 || sourceWidth<=0 || sourceHeight<=0) return target;
        double scale=Math.Min((double)target.Width/sourceWidth,(double)target.Height/sourceHeight);
        int width=Math.Clamp((int)Math.Round(sourceWidth*scale),1,target.Width);
        int height=Math.Clamp((int)Math.Round(sourceHeight*scale),1,target.Height);
        return new Rectangle(target.Left+(target.Width-width)/2,target.Top+(target.Height-height)/2,width,height);
    }
}
