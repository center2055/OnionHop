package io.github.center2055.onionhop.core.smart

/** Only countries with a risk profile of their own, and neighbours that must not be taken for one. */
private val ZONES_BY_COUNTRY = mapOf(
    "IR" to "Asia/Tehran Iran",
    "CN" to "Asia/Shanghai Asia/Urumqi Asia/Chongqing Asia/Chungking Asia/Harbin Asia/Kashgar PRC",
    "HK" to "Asia/Hong_Kong Hongkong",
    "MO" to "Asia/Macau Asia/Macao",
    "TM" to "Asia/Ashgabat Asia/Ashkhabad",
    "BY" to "Europe/Minsk",
    "RU" to "Europe/Moscow W-SU Europe/Kaliningrad Europe/Samara Europe/Ulyanovsk Europe/Astrakhan " +
        "Europe/Saratov Europe/Volgograd Europe/Kirov Asia/Yekaterinburg Asia/Omsk Asia/Novosibirsk " +
        "Asia/Barnaul Asia/Tomsk Asia/Novokuznetsk Asia/Krasnoyarsk Asia/Irkutsk Asia/Chita Asia/Yakutsk " +
        "Asia/Khandyga Asia/Vladivostok Asia/Ust-Nera Asia/Sakhalin Asia/Magadan Asia/Srednekolymsk " +
        "Asia/Kamchatka Asia/Anadyr",
    "MM" to "Asia/Yangon Asia/Rangoon",
    "EG" to "Africa/Cairo Egypt",
    "AZ" to "Asia/Baku",
    "AE" to "Asia/Dubai",
    "SA" to "Asia/Riyadh",
    "SY" to "Asia/Damascus",
    "VN" to "Asia/Ho_Chi_Minh Asia/Saigon",
    "KZ" to "Asia/Almaty Asia/Qyzylorda Asia/Qostanay Asia/Aqtobe Asia/Aqtau Asia/Atyrau Asia/Oral",
    "UZ" to "Asia/Tashkent Asia/Samarkand",
    "TJ" to "Asia/Dushanbe",
    "ET" to "Africa/Addis_Ababa",
    "CU" to "America/Havana Cuba",
    "PK" to "Asia/Karachi",
    "TR" to "Europe/Istanbul Asia/Istanbul Turkey",
    "IN" to "Asia/Kolkata Asia/Calcutta",
    "ID" to "Asia/Jakarta Asia/Pontianak Asia/Makassar Asia/Jayapura",
    "BD" to "Asia/Dhaka Asia/Dacca",
    "QA" to "Asia/Qatar",
    "BH" to "Asia/Bahrain",
    "OM" to "Asia/Muscat",
    "JO" to "Asia/Amman",
    "KW" to "Asia/Kuwait",
    "IQ" to "Asia/Baghdad",
    "VE" to "America/Caracas",
)

private val COUNTRY_BY_ZONE =
    ZONES_BY_COUNTRY.flatMap { (country, zones) -> zones.split(' ').map { it to country } }.toMap()

/** The country of an IANA time zone, if that zone hints at censorship. */
internal fun countryOfTimeZone(id: String?): String? = COUNTRY_BY_ZONE[id]
