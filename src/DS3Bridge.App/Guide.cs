namespace DS3Bridge.App;

internal static class Guide
{
    public static void ShowInstructions(IWin32Window? owner = null)
    {
        const string text =
            "1. Подключи геймпад к этому ПК USB-кабелем — программа сама сохранит Bluetooth-адрес ПК в геймпаде.\r\n" +
            "2. Выдерни USB-кабель.\r\n" +
            "3. Нажми кнопку PS — геймпад подключится по Bluetooth.\r\n\r\n" +
            "Если программа только что установлена, сначала перезагрузи ПК: нужно активировать драйвер Bluetooth.\r\n\r\n" +
            "В дальнейшем просто нажимай PS на геймпаде. При подключении кабеля программа автоматически переключится на USB.";

        if (owner is null)
            MessageBox.Show(text, "DS3Bridge — подключение", MessageBoxButtons.OK, MessageBoxIcon.Information);
        else
            MessageBox.Show(owner, text, "DS3Bridge — подключение", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }
}
