using Microsoft.Extensions.Caching.Memory;

namespace UpnvjSuruh.Api.Auth;

/// <summary>Jawaban atas "akun ini boleh dicoba masuk lagi sekarang?".</summary>
/// <param name="Boleh">Benar kalau percobaannya boleh dilayani.</param>
/// <param name="TungguLagi">Berapa lama lagi sampai boleh mencoba; nol kalau boleh sekarang.</param>
public readonly record struct IzinMasuk(bool Boleh, TimeSpan TungguLagi)
{
    public static IzinMasuk Silakan => new(true, TimeSpan.Zero);
}

/// <summary>
/// Pembatas tebakan password, dihitung per akun (NIM atau nomor HP yang diketik).
/// </summary>
/// <remarks>
/// Yang dihitung hanya percobaan yang GAGAL. Masuk yang berhasil menghapus hitungannya,
/// jadi pemilik akun yang salah ketik sekali dua kali tidak pernah merasakannya, sedangkan
/// penebak terkunci setelah <see cref="BatasLaju.GagalMasukPerAkun"/> kali dalam
/// <see cref="BatasLaju.JendelaGagalMasuk"/>.
///
/// Berlaku untuk identitas yang terdaftar maupun tidak, supaya 429 tidak bisa dipakai
/// membedakan NIM yang punya akun dari yang tidak.
///
/// Hitungannya hidup di memori satu proses. Dengan beberapa instansi di belakang load
/// balancer, yang diganti cukup kelas ini (Redis atau satu tabel).
/// </remarks>
public class PembatasMasuk(IMemoryCache cache, TimeProvider waktu)
{
    private sealed class Jejak
    {
        public DateTimeOffset MulaiJendela { get; set; }
        public int Gagal { get; set; }
    }

    private readonly Lock _gembok = new();

    private static string Kunci(string identitas) => $"gagal-masuk:{identitas.Trim()}";

    /// <summary>Apakah identitas ini masih boleh dicoba sekarang.</summary>
    public IzinMasuk Periksa(string identitas)
    {
        var sekarang = waktu.GetUtcNow();
        lock (_gembok)
        {
            if (!cache.TryGetValue(Kunci(identitas), out Jejak? jejak) || jejak is null) return IzinMasuk.Silakan;
            if (sekarang - jejak.MulaiJendela >= BatasLaju.JendelaGagalMasuk) return IzinMasuk.Silakan;
            if (jejak.Gagal < BatasLaju.GagalMasukPerAkun) return IzinMasuk.Silakan;

            return new IzinMasuk(false, jejak.MulaiJendela + BatasLaju.JendelaGagalMasuk - sekarang);
        }
    }

    /// <summary>Mencatat satu password yang salah untuk identitas ini.</summary>
    public void CatatGagal(string identitas)
    {
        var sekarang = waktu.GetUtcNow();
        var kunci = Kunci(identitas);
        lock (_gembok)
        {
            if (!cache.TryGetValue(kunci, out Jejak? jejak)
                || jejak is null
                || sekarang - jejak.MulaiJendela >= BatasLaju.JendelaGagalMasuk)
            {
                jejak = new Jejak { MulaiJendela = sekarang };
            }

            jejak.Gagal++;
            cache.Set(kunci, jejak, BatasLaju.JendelaGagalMasuk * 2);
        }
    }

    /// <summary>Menghapus hitungan setelah masuk berhasil.</summary>
    public void Bersihkan(string identitas)
    {
        lock (_gembok) cache.Remove(Kunci(identitas));
    }
}
