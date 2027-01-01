namespace VPNRouter.Core.Localization;

public static partial class Strings
{
    internal static string JsonObjectExpected => Ru
        ? "Внешний элемент JSON должен быть объектом в фигурных скобках."
        : "The JSON document must be an object enclosed in braces.";
    internal static string JsonCheckSyntax => Ru
        ? "Проверьте синтаксис JSON и повторяющиеся имена полей."
        : "Check the JSON syntax and look for duplicate field names.";
    internal static string JsonPosition(long line, long column) => Ru
        ? $"Ошибка в JSON. Строка {line}, позиция {column}."
        : $"Invalid JSON. Line {line}, column {column}.";
    internal static string JsonArrayExpected(string section) => Ru
        ? $"Поле {section} должно содержать массив в квадратных скобках."
        : $"Use an array in square brackets for {section}.";
    internal static string JsonTypeExpected(string section, int number) => Ru
        ? $"Элемент № {number} в {section} должен быть объектом с непустым текстовым полем type."
        : $"Entry {number} in {section} must be an object with a non-empty type string.";
    internal static string JsonTagExpected(string section, int number) => Ru
        ? $"У элемента № {number} в {section} поле tag должно быть строкой."
        : $"Entry {number} in {section} must have a string for tag.";
    internal static string JsonDuplicateTag => Ru
        ? "Укажите разные значения tag в outbounds и endpoints."
        : "Use unique tags across outbounds and endpoints.";
    internal static string JsonTransportExpected(int number) => Ru
        ? $"У элемента № {number} в outbounds поле transport должно быть объектом."
        : $"Use an object for transport in outbounds entry {number}.";
    internal static string JsonProxyRequired => Ru
        ? "Нужен прокси в outbounds или WireGuard в endpoints. Одних direct, block или dns недостаточно."
        : "Add a proxy in outbounds or a WireGuard endpoint. Direct, block or DNS alone cannot route a VPN.";
    internal static string JsonFeatureMissing(string feature) => Ru
        ? $"Эта сборка не поддерживает {feature}. Выберите другой профиль или совместимую сборку."
        : $"This build does not support {feature}. Choose another profile or a compatible build.";
    internal static string JsonSelectedFileUnavailable => Ru
        ? "Не удалось открыть файл. Выберите доступный файл JSON на этом устройстве."
        : "Could not open this file. Select a readable local JSON file.";
    internal static string JsonProfileWriteFailed => Ru
        ? "Не удалось сохранить изменения. Проверьте доступ к файлам и повторите попытку."
        : "Could not save your changes. Check file access and try again.";
    internal static string JsonProfileChanged => Ru
        ? "Выбор или настройки изменились. Проверьте профиль и повторите попытку."
        : "The selection or settings changed. Check the profile and try again.";
    internal static string JsonProfileWriteSkipped => Ru
        ? "В безопасном режиме настройки доступны только для чтения. Профили не изменены."
        : "Settings are read-only in safe mode. Your profiles have not changed.";
    internal static string JsonProfileRemovedCopyKept => Ru
        ? "Профиль удалён из списка. Копию для восстановления удалить не удалось."
        : "The profile was removed from the list. Its recovery copy could not be deleted.";
    internal static string JsonProfileRemoved(string name) => Ru
        ? $"Профиль «{name}» удалён из списка. Исходный файл сохранён."
        : $"Removed “{name}” from the list. The original file was kept.";
    internal static string JsonProfileAdded(string name, bool selected) => (Ru, selected) switch
    {
        (true, true) => $"Профиль «{name}» добавлен и выбран.",
        (true, false) => $"Профиль «{name}» добавлен. Выбор не изменился.",
        (false, true) => $"Added and selected “{name}”.",
        _ => $"Added “{name}”. Your selection has not changed.",
    };
}
