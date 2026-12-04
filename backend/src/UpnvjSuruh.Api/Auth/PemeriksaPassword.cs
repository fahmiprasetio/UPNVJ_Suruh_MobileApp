using Microsoft.AspNetCore.Identity;
using UpnvjSuruh.Api.Domain;

namespace UpnvjSuruh.Api.Auth;

/// <summary>
/// Mencari akun dari identitas masuk dan memeriksa passwordnya. Dipakai bersama oleh masuk,
/// hapus akun, dan aksi sensitif lain supaya aturannya tidak bisa berbeda di satu tempat.
/// </summary>
public class PemeriksaPassword(IPasswordHasher<User> passwordHasher)
{
    /// <summary>
    /// Sidik palsu supaya identitas yang tidak terdaftar tetap menjalankan satu putaran
    /// PBKDF2. Tanpa ini, waktu respons membedakan "akun tidak ada" dari "password salah".
    /// </summary>
    private static readonly string HashPalsu = new PasswordHasher<User>().HashPassword(
        new User { Name = "-", Phone = "-" }, "ponytail-dummy-tidak-pernah-cocok");

    /// <summary>
    /// Identitas berawalan 0 adalah nomor HP (NIM UPNVJ tidak pernah diawali 0); selain itu
    /// dianggap NIM.
    /// </summary>
    public static bool AdalahNomorHp(string identitas) => identitas.StartsWith('0');

    public static IQueryable<User> MenurutIdentitas(IQueryable<User> users, string identitas)
    {
        var nilai = identitas.Trim();
        return AdalahNomorHp(nilai)
            ? users.Where(u => u.Phone == nilai)
            : users.Where(u => u.Nim == nilai);
    }

    /// <summary>
    /// Benar kalau password cocok. Akun <c>null</c> atau tanpa password tetap menjalankan
    /// satu putaran hash dan selalu salah.
    /// </summary>
    public bool Cocok(User? user, string password)
    {
        if (user?.PasswordHash is null)
        {
            passwordHasher.VerifyHashedPassword(new User { Name = "-", Phone = "-" }, HashPalsu, password);
            return false;
        }

        var hasil = passwordHasher.VerifyHashedPassword(user, user.PasswordHash, password);
        if (hasil == PasswordVerificationResult.SuccessRehashNeeded)
        {
            user.PasswordHash = passwordHasher.HashPassword(user, password);
        }

        return hasil != PasswordVerificationResult.Failed;
    }

    public string Hash(User user, string password) => passwordHasher.HashPassword(user, password);
}
