package com.contoso.analytics;

import java.util.concurrent.atomic.AtomicInteger;

/** Stand-in analytics SDK: counts the events it records. */
public final class Analytics {
    public static final String VERSION = "2.4.0";
    private static final Analytics SHARED = new Analytics();
    private final AtomicInteger events = new AtomicInteger();

    private Analytics() {}

    public static Analytics shared() { return SHARED; }

    /** Records an event; returns the number of events recorded so far. */
    public int track(String name) { return events.incrementAndGet(); }
}
