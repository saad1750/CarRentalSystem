using Microsoft.AspNetCore.Html;

namespace CarRental.Web.Services;

// Ensartede streg-ikoner (SVG) i stedet for emojis, som ser forskellige ud på Windows, Mac og mobil.
// Farven følger teksten (currentColor), så ikonerne kan farves med CSS. Brug: @Icons.Users
public static class Icons
{
    private static HtmlString Svg(string paths) => new(
        "<svg class=\"icon\" viewBox=\"0 0 24 24\" width=\"18\" height=\"18\" fill=\"none\" stroke=\"currentColor\" " +
        "stroke-width=\"1.6\" stroke-linecap=\"round\" stroke-linejoin=\"round\" aria-hidden=\"true\">" + paths + "</svg>");

    public static readonly HtmlString Users = Svg("<circle cx=\"9\" cy=\"8\" r=\"3.2\"/><path d=\"M3 19c.6-3.2 3-5 6-5s5.4 1.8 6 5\"/><path d=\"M16 5.2a3 3 0 0 1 0 5.6M18 14.4c1.7.6 2.8 2.2 3 4.6\"/>");
    public static readonly HtmlString Pin = Svg("<path d=\"M12 21s-6.5-6.1-6.5-11a6.5 6.5 0 0 1 13 0c0 4.9-6.5 11-6.5 11z\"/><circle cx=\"12\" cy=\"10\" r=\"2.3\"/>");
    public static readonly HtmlString Check = Svg("<path d=\"M5 12.5l4.2 4.2L19 7\"/>");
    public static readonly HtmlString Shield = Svg("<path d=\"M12 3l7 3v5.5c0 4.4-3 8-7 9.5-4-1.5-7-5.1-7-9.5V6z\"/><path d=\"M8.8 12.2l2.2 2.2 4.2-4.4\"/>");
    public static readonly HtmlString Sparkle = Svg("<path d=\"M12 3l1.8 5.2L19 10l-5.2 1.8L12 17l-1.8-5.2L5 10l5.2-1.8z\"/><path d=\"M19 16l.7 1.8 1.8.7-1.8.7L19 21l-.7-1.8-1.8-.7 1.8-.7z\"/>");
    public static readonly HtmlString Calendar = Svg("<rect x=\"3.5\" y=\"5\" width=\"17\" height=\"15.5\" rx=\"2\"/><path d=\"M3.5 9.5h17M8 3v4M16 3v4\"/>");
    public static readonly HtmlString Bolt = Svg("<path d=\"M13 2.5L5 13.5h6l-1 8 8-11h-6z\"/>");
    public static readonly HtmlString Flag = Svg("<path d=\"M5 21V4M5 4h11l-2 4 2 4H5\"/>");
    public static readonly HtmlString Car = Svg("<path d=\"M4 16v-3.5l2-5h12l2 5V16\"/><path d=\"M3 16h18v2.5H3z\"/><circle cx=\"7.5\" cy=\"18.5\" r=\"1.6\"/><circle cx=\"16.5\" cy=\"18.5\" r=\"1.6\"/>");
    public static readonly HtmlString Eye = Svg("<path d=\"M2 12s3.6-6.5 10-6.5S22 12 22 12s-3.6 6.5-10 6.5S2 12 2 12z\"/><circle cx=\"12\" cy=\"12\" r=\"2.8\"/>");
    public static readonly HtmlString Info = Svg("<circle cx=\"12\" cy=\"12\" r=\"9\"/><path d=\"M12 11v5.5M12 7.6v.1\"/>");
}
