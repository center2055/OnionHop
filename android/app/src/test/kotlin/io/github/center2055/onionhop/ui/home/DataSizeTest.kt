package io.github.center2055.onionhop.ui.home

import io.github.center2055.onionhop.ui.home.DataSize.Unit.GIGABYTE
import io.github.center2055.onionhop.ui.home.DataSize.Unit.KILOBYTE
import io.github.center2055.onionhop.ui.home.DataSize.Unit.MEGABYTE
import org.junit.Assert.assertEquals
import org.junit.Test

class DataSizeTest {
    @Test
    fun `nothing is zero, and a little is more than that`() {
        assertEquals(DataSize(0.0, KILOBYTE, 0), dataSizeOf(0))
        assertEquals(DataSize(0.1, KILOBYTE, 1), dataSizeOf(1))
        assertEquals(DataSize(0.9, KILOBYTE, 1), dataSizeOf(900))
    }

    @Test
    fun `only small numbers have a decimal`() {
        assertEquals(DataSize(9.94, KILOBYTE, 1), dataSizeOf(9_940))
        assertEquals(DataSize(9.95, KILOBYTE, 0), dataSizeOf(9_950))
        assertEquals(DataSize(32.8, MEGABYTE, 0), dataSizeOf(32_800_000))
    }

    @Test
    fun `no number has four digits before gigabytes`() {
        assertEquals(DataSize(999.4, KILOBYTE, 0), dataSizeOf(999_400))
        assertEquals(DataSize(0.9995, MEGABYTE, 1), dataSizeOf(999_500))
        assertEquals(DataSize(1.5, GIGABYTE, 1), dataSizeOf(1_500_000_000))
        assertEquals(DataSize(5_000.0, GIGABYTE, 0), dataSizeOf(5_000_000_000_000))
    }
}
