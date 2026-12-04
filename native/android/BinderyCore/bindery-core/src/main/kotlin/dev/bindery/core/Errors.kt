// Bindery core — errors that cross the boundary (§4.3).

package dev.bindery.core

/**
 * Thrown by a handler to report a typed error. Arrives in .NET as `NativeServiceException` with the same
 * [code], message and [details].
 */
public class BinderyError private constructor(
    public val kind: Kind,
    public val code: String,
    message: String,
    public val details: Map<String, String>,
) : Exception(message) {

    public enum class Kind { SERVICE, NOT_IMPLEMENTED, PROTOCOL_ERROR }

    public constructor(code: String, message: String, details: Map<String, String> = emptyMap()) :
        this(Kind.SERVICE, code, message, details)

    override val message: String get() = super.message ?: ""

    override fun toString(): String = "$code: $message"

    public companion object {
        /** The initial body of a scaffolded handler. Arrives as `NativeMethodNotImplementedException`. */
        @JvmStatic public fun notImplemented(): BinderyError =
            BinderyError(Kind.NOT_IMPLEMENTED, "notImplemented", "not implemented", emptyMap())

        /** A value that cannot be encoded or decoded (BND9004). */
        @JvmStatic public fun codec(message: String): BinderyError =
            BinderyError(Kind.PROTOCOL_ERROR, "BND9004", message, emptyMap())

        internal fun protocol(code: String, message: String): BinderyError =
            BinderyError(Kind.PROTOCOL_ERROR, code, message, emptyMap())
    }
}
