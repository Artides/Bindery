package dev.bindery.generated.contosogolden

import dev.bindery.core.BinderyContext
import dev.bindery.core.BinderyError
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.flow

/**
 * Native implementation of `Contoso.Golden.IGoldenService` (`contoso.golden/golden`).
 * This file is yours: Bindery created it once and will never change it.
 */
class GoldenService(private val context: BinderyContext) : GoldenServiceProtocol {
    override suspend fun echo(value: AllTypes): AllTypes = throw BinderyError.notImplemented()

    override suspend fun ping() { throw BinderyError.notImplemented() }

    override fun count(to: Int): Flow<Int> = flow { throw BinderyError.notImplemented() }

    override suspend fun ask(question: String): String? = throw BinderyError.notImplemented()

    override fun mark(label: String) { throw BinderyError.notImplemented() }

    override fun describe(value: AllTypes): Nested = throw BinderyError.notImplemented()

    override fun measure(width: Int): Int = throw BinderyError.notImplemented()
}
