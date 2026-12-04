# The bridge is reached through JNI only (D4, D5): keep its fixed surface.
-keep class dev.bindery.core.BinderyCore {
    public static *** initialize(...);
    public static *** send(...);
    private static native *** onMessage(...);
}
-keep class dev.bindery.core.BinderyResultActivity
-keep class dev.bindery.core.BinderyInitProvider
