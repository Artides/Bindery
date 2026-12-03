namespace SpikeApp;

[Register ("AppDelegate")]
public class AppDelegate : UIApplicationDelegate {
	public override bool FinishedLaunching (UIApplication application, NSDictionary? launchOptions)
	{
		_ = Task.Run (async () => {
			string result;
			try { result = await Bindery.Spike.SpikeRunner.RunAsync (); }
			catch (Exception ex) { result = $"BINDERY_M0 RESULT: FAIL exception={ex}"; }
			Console.WriteLine (result);
			Environment.Exit (result.Contains ("PASS") ? 0 : 1);
		});
		return true;
	}

	public override UISceneConfiguration GetConfiguration (UIApplication application, UISceneSession connectingSceneSession, UISceneConnectionOptions options)
		=> new UISceneConfiguration ("Default Configuration", connectingSceneSession.Role);
}
