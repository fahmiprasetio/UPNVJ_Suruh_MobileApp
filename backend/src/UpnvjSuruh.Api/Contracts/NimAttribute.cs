using System.ComponentModel.DataAnnotations;
using System.Text.RegularExpressions;

namespace UpnvjSuruh.Api.Contracts;

/// <summary>
/// NIM UPNVJ: tepat 10 angka, tidak diawali 0. Yang diawali 0 pasti nomor HP, dan aturan
/// itulah yang membuat satu kolom "NIM / No. HP" di layar masuk bisa dibedakan tanpa
/// tebakan.
/// </summary>
[AttributeUsage(AttributeTargets.Property, AllowMultiple = false)]
public sealed partial class NimAttribute : ValidationAttribute
{
    public override bool IsValid(object? nilai)
    {
        if (nilai is null) return true;
        return nilai is string teks && Pola().IsMatch(teks.Trim());
    }

    public override string FormatErrorMessage(string nama) =>
        "NIM harus 10 angka, sesuai yang tertera di KTM.";

    public static bool Sah(string? teks) => teks is not null && Pola().IsMatch(teks);

    [GeneratedRegex(@"^[1-9]\d{9}$")]
    private static partial Regex Pola();
}
