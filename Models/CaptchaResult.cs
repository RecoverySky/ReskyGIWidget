namespace ReskyGIWidget.Models;

/// <summary>
/// Result of the Geetest widget shown in the verification window.
/// MiHoYo currently uses Geetest v4 when createVerification is called with
/// captcha_version=v4, but the legacy v3 payload is kept as a fallback.
/// </summary>
public sealed class CaptchaResult
{
    public bool IsV4 { get; set; }

    // Geetest v4 (captcha_id / gt4.js)
    public string LotNumber { get; set; } = "";
    public string CaptchaOutput { get; set; } = "";
    public string PassToken { get; set; } = "";
    public string GenTime { get; set; } = "";

    // Geetest v3 (gt + challenge / gt.js)
    public string Challenge { get; set; } = "";
    public string Validate { get; set; } = "";
    public string Seccode { get; set; } = "";
}
