namespace Bindery;

/// <summary>A native UI view returned by a Bindery service.</summary>
public sealed record NativeView
{
#if IOS
    public UIKit.UIView View { get; }

    internal NativeView(UIKit.UIView view) => View = view ?? throw new ArgumentNullException(nameof(view));
#elif ANDROID
    public Android.Views.View View { get; }

    internal NativeView(Android.Views.View view) => View = view ?? throw new ArgumentNullException(nameof(view));
#else
    private NativeView() { }
#endif
}
