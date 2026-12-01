using Foundation;

namespace OnCue;

/// <summary>
/// UIKit scene lifecycle: required for apps built with the iOS 27 SDK (they crash at launch on iOS 27 without it).
/// Info.plist's UIApplicationSceneManifest names this class. URLs and backgrounding arrive through the scene
/// callbacks, wired in MauiProgram.
/// </summary>
[Register("SceneDelegate")]
public class SceneDelegate : MauiUISceneDelegate;
