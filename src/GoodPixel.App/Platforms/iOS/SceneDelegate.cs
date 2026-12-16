using Foundation;
using UIKit;

namespace GoodPixel.App;

[Register("SceneDelegate")]
public class SceneDelegate : MauiUISceneDelegate
{
    public override void WillConnect(UIScene scene, UISceneSession session, UISceneConnectionOptions connectionOptions)
    {
        base.WillConnect(scene, session, connectionOptions);
        foreach (var ctx in connectionOptions.UrlContexts)
        {
            AppDelegate.Receive(ctx.Url);
        }
    }

    public override void OpenUrlContexts(UIScene scene, NSSet<UIOpenUrlContext> urlContexts)
    {
        base.OpenUrlContexts(scene, urlContexts);
        foreach (var ctx in urlContexts)
        {
            AppDelegate.Receive(ctx.Url);
        }
    }
}
