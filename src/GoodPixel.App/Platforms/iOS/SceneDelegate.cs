using Foundation;
using UIKit;

namespace GoodPixel.App;

[Register("SceneDelegate")]
public class SceneDelegate : MauiUISceneDelegate
{
    public override void WillConnect(UIScene scene, UISceneSession session, UISceneConnectionOptions connectionOptions)
    {
        base.WillConnect(scene, session, connectionOptions);

        // iOS hands over nil (not an empty set) when the launch isn't opening a file.
        if (connectionOptions?.UrlContexts is { } contexts)
        {
            foreach (var ctx in contexts)
            {
                AppDelegate.Receive(ctx.Url);
            }
        }
    }

    public override bool OpenUrl(UIScene scene, NSSet<UIOpenUrlContext> urlContexts)
    {
        var handled = base.OpenUrl(scene, urlContexts);
        if (urlContexts is null)
        {
            return handled;
        }

        foreach (var ctx in urlContexts)
        {
            AppDelegate.Receive(ctx.Url);
            handled = true;
        }

        return handled;
    }
}
