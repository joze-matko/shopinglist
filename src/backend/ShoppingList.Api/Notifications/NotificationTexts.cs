namespace ShoppingList.Api.Notifications;

/// <summary>Server-side notification texts (sl, en; other languages fall back to English).</summary>
public static class NotificationTexts
{
    public static string ItemsAdded(string? lang, string actor, int count, string list) => lang switch
    {
        "sl" => count == 1 ? $"{actor} je dodal(a) 1 izdelek na seznam {list}" : $"{actor} je dodal(a) {count} {SlItems(count)} na seznam {list}",
        _ => count == 1 ? $"{actor} added 1 item to {list}" : $"{actor} added {count} items to {list}",
    };

    public static string ListChanged(string? lang, string actor, string list) => lang switch
    {
        "sl" => $"{actor} je posodobil(a) seznam {list}",
        _ => $"{actor} updated {list}",
    };

    public static string TripCompleted(string? lang, string actor, string list) => lang switch
    {
        "sl" => $"{actor} je zaključil(a) nakup: {list}",
        _ => $"{actor} finished shopping: {list}",
    };

    public static string SeveralPeople(string? lang, int n) => lang == "sl" ? $"{n} osebe" : $"{n} people";

    public static string InvitationTitle(string? lang) => lang == "sl" ? "Novo povabilo" : "New invitation";

    public static string Invitation(string? lang, string inviter, string target) => lang switch
    {
        "sl" => $"{inviter} vas vabi: {target}",
        _ => $"{inviter} invited you to {target}",
    };

    private static string SlItems(int n) => (n % 100) switch { 1 => "izdelek", 2 => "izdelka", 3 or 4 => "izdelke", _ => "izdelkov" };
}
