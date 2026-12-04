using System.Net.Http.Headers;
using Microsoft.AspNetCore.Identity;
using UpnvjSuruh.Api.Domain;

namespace UpnvjSuruh.Api.Tests;

/// <summary>Bahan bersama tes akun: password uji, foto KTM uji, dan pendaftaran multipart.</summary>
public static class UjiAkun
{
    public const string PasswordUji = "sandiUji12345";

    /// <summary>PNG 1x1 yang sah menurut <c>ValidasiGambar</c>. Isi gambarnya tidak penting:
    /// pemeriksa KTM di tes adalah <see cref="PemeriksaKtmPalsu"/>.</summary>
    public static readonly byte[] FotoKtmUji = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNkYPhfDwAChwGA60e6kgAAAABJRU5ErkJggg==");

    public static string Hash(string password = PasswordUji) =>
        new PasswordHasher<User>().HashPassword(new User { Name = "-", Phone = "-" }, password);

    public static string NimBaru() => "2" + Random.Shared.NextInt64(100000000, 999999999);

    public static string NomorBaru() => "08" + Random.Shared.NextInt64(100000000, 999999999);

    public static Task<HttpResponseMessage> DaftarAsync(
        HttpClient klien,
        string nim,
        string noHp,
        string nama = "Mahasiswa Uji",
        string password = PasswordUji,
        byte[]? foto = null,
        string namaBerkas = "ktm.png",
        IReadOnlyDictionary<string, string>? tambahan = null)
    {
        var isi = new MultipartFormDataContent
        {
            { new StringContent(nama), "Nama" },
            { new StringContent(nim), "Nim" },
            { new StringContent(noHp), "NoHp" },
            { new StringContent(password), "Password" },
        };

        var gambar = new ByteArrayContent(foto ?? FotoKtmUji);
        gambar.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        isi.Add(gambar, "FotoKtm", namaBerkas);

        foreach (var (kunci, nilai) in tambahan ?? new Dictionary<string, string>())
        {
            isi.Add(new StringContent(nilai), kunci);
        }

        return klien.PostAsync("/api/auth/daftar", isi);
    }
}
