package io.github.center2055.onionhop.core.bridge

import org.junit.Assert.assertEquals
import org.junit.Assert.assertSame
import org.junit.Test

class FrontRulesTest {
    private val broker = "url=https://1098762253.rsc.cdn77.org"
    private val sqs = valid(snowflake("sqsqueue=https://sqs.us-east-2.amazonaws.com/4903/snowflake-broker sqscreds=x"))

    @Test
    fun `names the hosts a line contacts`() {
        assertEquals(
            listOf("www.phpmyadmin.net", "cdn.zk.mk"),
            valid(snowflake("$broker front=www.phpmyadmin.net,cdn.zk.mk")).contactHosts(),
        )
        assertEquals(listOf("sqs.us-east-2.amazonaws.com"), sqs.contactHosts())
        assertEquals(listOf("1098762253.rsc.cdn77.org"), valid(snowflake(broker)).contactHosts())
        val address = "[2001:db8:1d30:ff54:bba:de27:3861:ff8c]:443"
        assertEquals(listOf("rabbithole2.net"), valid(webtunnel(address, "https://rabbithole2.net/4kHLbQ")).contactHosts())
        val redirected = valid(webtunnel(address, "https://a.example/x") + " addr=b.example:8443")
        assertEquals(listOf("b.example"), redirected.contactHosts())
        assertEquals(emptyList<String>(), valid(obfs4("1.2.3.4:443")).contactHosts())
        assertEquals(emptyList<String>(), valid(vanilla("1.2.3.4:443")).contactHosts())
    }

    @Test
    fun `removes dead fronts from snowflake lines`() {
        val dead = setOf("CDN.zk.mk", "img.icons8.com")
        assertEquals(
            snowflake("$broker front=www.phpmyadmin.net ice=stun:a.example:3478"),
            valid(snowflake("$broker front=www.phpmyadmin.net,cdn.zk.mk ice=stun:a.example:3478")).withoutFronts(dead).raw,
        )
        assertEquals(
            snowflake("$broker fronts=wiki.gnome.org,cdn.kde.org"),
            valid(snowflake("$broker fronts=wiki.gnome.org,img.icons8.com,cdn.kde.org")).withoutFronts(dead).raw,
        )
    }

    @Test
    fun `never removes all fronts`() {
        val snowflake = valid(snowflake("$broker fronts=a.example,b.example"))
        assertSame(snowflake, snowflake.withoutFronts(setOf("a.example", "b.example")))
        val meek = valid("meek_lite 192.0.2.20:80 url=https://m.example front=a.example")
        assertSame(meek, meek.withoutFronts(setOf("a.example")))
        val targets = valid("meek_lite 192.0.2.20:80 targets=https://m.example|a.example,https://n.example|b.example")
        assertSame(targets, targets.withoutFronts(setOf("a.example", "b.example")))
    }

    @Test
    fun `removes dead fronts and empty targets from meek lines`() {
        val start = "meek_lite 192.0.2.20:80"
        val line = valid("$start targets=https://m.example|a.example+b.example,https://n.example|a.example")
        assertEquals("$start targets=https://m.example|b.example", line.withoutFronts(setOf("a.example")).raw)
    }

    @Test
    fun `leaves SQS and AMP lines alone`() {
        assertSame(sqs, sqs.withoutFronts(setOf("sqs.us-east-2.amazonaws.com")))
        assertSame(sqs, sqs.viaAmpCache())
        val amp = valid(snowflake("$broker fronts=a.example,b.example")).viaAmpCache()
        assertEquals(emptyList<String>(), amp.removableFronts())
        assertSame(amp, amp.withoutFronts(setOf("www.google.com")))
        assertSame(amp, amp.viaAmpCache())
    }

    @Test
    fun `moves a snowflake line behind the AMP cache`() {
        val stun = "ice=stun:stun.l.google.com:19302,stun:stun.antisip.com:3478,stun:stun.bluesip.net:3478," +
            "stun:stun.dus.net:3478,stun:stun.epygi.com:3478 utls-imitate=hellorandomizedalpn"
        val line = valid(snowflake("fingerprint=$SNOWFLAKE_FINGERPRINT $broker/ fronts=www.cdn77.com,www.phpmyadmin.net $stun"))
        val expected = "fingerprint=$SNOWFLAKE_FINGERPRINT $stun url=https://snowflake-broker.torproject.net/ " +
            "ampcache=https://cdn.ampproject.org/ front=www.google.com"
        assertEquals(snowflake(expected), line.viaAmpCache().raw)
        assertEquals(323, torArgumentBytes(expected.split(' ')))
        assertEquals(line.viaAmpCache(), valid(line.viaAmpCache().raw))
    }

    @Test
    fun `does not make a line too long for Tor`() {
        val line = valid(snowflake("$broker ice=${"stun:a.example:3478,".repeat(22)}stun:b.example:3478"))
        assertSame(line, line.viaAmpCache())
    }

    @Test
    fun `asks each front for the host behind it`() {
        val line = valid(snowflake("url=https://broker.example/ fronts=a.example,b.example"))
        assertEquals(
            listOf(FrontCheck("a.example", "broker.example"), FrontCheck("b.example", "broker.example")),
            line.frontChecks(),
        )
    }
}
