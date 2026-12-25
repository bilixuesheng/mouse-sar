package top.xueshg.mousesar

object Lab { @JvmField var off = ""; operator fun get(k: String) = k in off.split(",") }
