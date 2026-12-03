namespace SpikeAndroidApp;

[Activity(Label = "@string/app_name", MainLauncher = true)]
public class MainActivity : Activity
{
    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        SetContentView(Resource.Layout.activity_main);
        var ctx = ApplicationContext!;
        _ = Task.Run(async () =>
        {
            string result;
            try { result = await Bindery.Spike.SpikeRunner.RunAsync(ctx); }
            catch (Exception ex) { result = $"BINDERY_M0 RESULT: FAIL exception={ex}"; }
            Android.Util.Log.Info("BINDERY_M0", result);
        });
    }
}
