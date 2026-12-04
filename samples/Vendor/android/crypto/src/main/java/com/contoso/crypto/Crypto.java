package com.contoso.crypto;

/** Stand-in crypto SDK. */
public final class Crypto {
    public static final String VERSION = "1.0.3";

    private Crypto() {}

    /** 32-bit FNV-1a, as an unsigned value. */
    public static long checksum(byte[] data) {
        int hash = 0x811C9DC5;
        for (byte b : data) {
            hash ^= (b & 0xFF);
            hash *= 0x01000193;
        }
        return hash & 0xFFFFFFFFL;
    }
}
