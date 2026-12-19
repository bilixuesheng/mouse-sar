package top.xueshg.mousesar.keyboard

/** One key button: its label, Windows virtual-key code and relative width in its row. */
internal data class KeyCap(val label: String, val key: Int, val width: Float = 1f)

private const val BACKSPACE = 0x08
private const val TAB = 0x09
private const val ENTER = 0x0D
private const val SHIFT = 0x10
private const val CTRL = 0x11
private const val ALT = 0x12
private const val CAPS_LOCK = 0x14
private const val ESC = 0x1B
private const val SPACE = 0x20
private const val PAGE_UP = 0x21
private const val PAGE_DOWN = 0x22
private const val END = 0x23
private const val HOME = 0x24
private const val LEFT = 0x25
private const val UP = 0x26
private const val RIGHT = 0x27
private const val DOWN = 0x28
private const val DELETE = 0x2E
private const val WIN = 0x5B
private const val F1 = 0x70

/** Letters and digits: their virtual-key code is the ASCII code of the uppercase character. */
private fun chars(text: String) = text.map { KeyCap(it.toString(), it.code) }

/** 竖屏: common function and modifier keys under the text field. */
internal val FUNCTION_ROWS = listOf(
    listOf(KeyCap("Esc", ESC), KeyCap("Tab", TAB), KeyCap("Ctrl", CTRL), KeyCap("Shift", SHIFT), KeyCap("Alt", ALT), KeyCap("Win", WIN)),
    listOf(KeyCap("Home", HOME), KeyCap("End", END), KeyCap("PgUp", PAGE_UP), KeyCap("PgDn", PAGE_DOWN), KeyCap("Del", DELETE), KeyCap("⌫", BACKSPACE)),
    listOf(KeyCap("←", LEFT), KeyCap("↑", UP), KeyCap("↓", DOWN), KeyCap("→", RIGHT), KeyCap("空格", SPACE), KeyCap("回车", ENTER)),
)

/** 横屏: full PC keyboard. */
internal val FULL_KEYBOARD = listOf(
    listOf(KeyCap("Esc", ESC)) + (1..12).map { KeyCap("F$it", F1 + it - 1) } + KeyCap("Del", DELETE),
    listOf(KeyCap("`", 0xC0)) + chars("1234567890") +
        listOf(KeyCap("-", 0xBD), KeyCap("=", 0xBB), KeyCap("⌫", BACKSPACE, 1.6f)),
    listOf(KeyCap("Tab", TAB, 1.5f)) + chars("QWERTYUIOP") +
        listOf(KeyCap("[", 0xDB), KeyCap("]", 0xDD), KeyCap("\\", 0xDC, 1.1f)),
    listOf(KeyCap("Caps", CAPS_LOCK, 1.8f)) + chars("ASDFGHJKL") +
        listOf(KeyCap(";", 0xBA), KeyCap("'", 0xDE), KeyCap("Enter", ENTER, 1.8f)),
    listOf(KeyCap("Shift", SHIFT, 2.3f)) + chars("ZXCVBNM") +
        listOf(KeyCap(",", 0xBC), KeyCap(".", 0xBE), KeyCap("/", 0xBF), KeyCap("Shift", SHIFT, 1.3f), KeyCap("↑", UP)),
    listOf(
        KeyCap("Ctrl", CTRL, 1.3f), KeyCap("Win", WIN), KeyCap("Alt", ALT), KeyCap("空格", SPACE, 5.5f),
        KeyCap("Alt", ALT), KeyCap("Ctrl", CTRL), KeyCap("←", LEFT), KeyCap("↓", DOWN), KeyCap("→", RIGHT),
    ),
)
