using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using UpnvjSuruh.Api.Auth;
using UpnvjSuruh.Api.Contracts;
using UpnvjSuruh.Api.Data;
using UpnvjSuruh.Api.Domain;

namespace UpnvjSuruh.Api.Tests;

/// <summary>
/// Daftar order dari sudut pandang admin.
///
/// Admin tidak lagi menentukan harga Jalur B, itu sekarang tawar-menawar langsung antara
/// klien dan runner. Yang tersisa untuk admin murni memantau: melihat semua order yang
/// berjalan tanpa perlu tahu id-nya lebih dulu, disaring statusnya kalau perlu.
/// </summary>
public class AdminOrderTests(DatabaseApiFactory pabrik) : IClassFixture<DatabaseApiFactory>
{
    private static string NomorBaru() => "08" + Random.Shared.NextInt64(100000000, 999999999);

    private async Task<HttpClient> AkunAsync(params UserRole[] roles)
    {
        var user = new User
        {
            Name = "Uji " + Guid.NewGuid().ToString("N")[..6],
            Phone = NomorBaru(),
            Roles = [.. roles],
        };

        using (var lingkup = pabrik.Services.CreateScope())
        {
            var db = lingkup.ServiceProvider.GetRequiredService<AppDbContext>();
            db.Users.Add(user);
            await db.SaveChangesAsync();
        }

        var (token, _) = new TokenService(Options.Create(new JwtOptions
        {
            Issuer = ApiFactory.Issuer,
            Audience = ApiFactory.Audience,
            SigningKey = ApiFactory.SigningKey,
            MasaBerlakuMenit = 60,
        })).Terbitkan(user);

        var klien = pabrik.CreateClient();
        klien.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return klien;
    }

    private static async Task<OrderResponse> PermintaanJalurBAsync(HttpClient klien)
    {
        var jawaban = await klien.PostAsJsonAsync("/api/orders/jalur-b", new
        {
            ServiceType = nameof(ServiceType.PermintaanLain),
            Deskripsi = "Kos dua kamar, sudah lama tidak disapu.",
            JadwalMulai = DateTime.UtcNow.AddDays(1),
            HargaUsulan = 100000m,
        });
        jawaban.EnsureSuccessStatusCode();
        return (await jawaban.Content.ReadFromJsonAsync<OrderResponse>())!;
    }

    private static Task<HalamanResponse<OrderResponse>?> DaftarAsync(HttpClient admin, string kueri) =>
        admin.GetFromJsonAsync<HalamanResponse<OrderResponse>>($"/api/admin/orders?{kueri}");

    // API mengirim enum sebagai nama; opsi bawaan `GetFromJsonAsync` membaca enum sebagai
    // angka, jadi pembacaannya diberi pengubah yang sama dengan yang dipasang server.
    private static readonly JsonSerializerOptions OpsiEnum = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    private static async Task<Dictionary<OrderStatus, int>> RingkasanAsync(HttpClient admin)
    {
        var baris = await admin.GetFromJsonAsync<List<RingkasanStatusOrderResponse>>(
            "/api/admin/orders/ringkasan-status", OpsiEnum);
        return baris!.ToDictionary(b => b.Status, b => b.Jumlah);
    }

    private static async Task<List<RingkasanBulananOrderResponse>> BulananAsync(
        HttpClient admin, int bulan = 6) =>
        (await admin.GetFromJsonAsync<List<RingkasanBulananOrderResponse>>(
            $"/api/admin/orders/ringkasan-bulanan?bulan={bulan}", OpsiEnum))!;

    /// <summary>Kunci bulan berjalan, dalam bentuk yang dipakai endpoint.</summary>
    private static string BulanIni() =>
        DateTime.UtcNow.ToString("yyyy-MM", CultureInfo.InvariantCulture);

    // --- Penjagaan ---

    [Fact]
    public async Task TanpaTokenDitolak()
    {
        var jawaban = await pabrik.CreateClient().GetAsync("/api/admin/orders");

        Assert.Equal(HttpStatusCode.Unauthorized, jawaban.StatusCode);
    }

    [Theory]
    [InlineData(UserRole.Klien)]
    [InlineData(UserRole.Runner)]
    public async Task YangBukanAdminDitolak(UserRole peran)
    {
        // Daftar ini tidak menyaring berdasarkan kepemilikan sama sekali, jadi satu peran
        // yang meleset di sini membuka seluruh order beserta nama dan alamat pemesannya.
        var bukanAdmin = await AkunAsync(peran);

        var jawaban = await bukanAdmin.GetAsync("/api/admin/orders");

        Assert.Equal(HttpStatusCode.Forbidden, jawaban.StatusCode);
    }

    // --- Daftar pemantauan ---

    [Fact]
    public async Task RingkasanStatusMenghitungOrderMenurutStatusnya()
    {
        var klien = await AkunAsync(UserRole.Klien);
        var admin = await AkunAsync(UserRole.Admin);

        // Selisih, bukan angka mutlak: basis data kelas ini dipakai bersama tes lain, jadi
        // order dari tes sebelumnya sudah ikut terhitung dan angka yang dipatok mati akan
        // gagal hanya karena urutan jalan tes berubah.
        var sebelum = await RingkasanAsync(admin);

        var selesai = await PermintaanJalurBAsync(klien);
        var batal = await PermintaanJalurBAsync(klien);

        using (var lingkup = pabrik.Services.CreateScope())
        {
            var db = lingkup.ServiceProvider.GetRequiredService<AppDbContext>();
            (await db.Orders.SingleAsync(o => o.Id == selesai.Id)).Status = OrderStatus.Selesai;
            (await db.Orders.SingleAsync(o => o.Id == batal.Id)).Status = OrderStatus.Batal;
            await db.SaveChangesAsync();
        }

        var sesudah = await RingkasanAsync(admin);

        Assert.Equal(
            sebelum.GetValueOrDefault(OrderStatus.Selesai) + 1,
            sesudah.GetValueOrDefault(OrderStatus.Selesai));
        Assert.Equal(
            sebelum.GetValueOrDefault(OrderStatus.Batal) + 1,
            sesudah.GetValueOrDefault(OrderStatus.Batal));
    }

    [Fact]
    public async Task RingkasanStatusTidakMenyertakanStatusTanpaOrder()
    {
        var admin = await AkunAsync(UserRole.Admin);

        var baris = await admin.GetFromJsonAsync<List<RingkasanStatusOrderResponse>>(
            "/api/admin/orders/ringkasan-status", OpsiEnum);

        Assert.All(baris!, b => Assert.True(b.Jumlah > 0));
    }

    [Fact]
    public async Task RingkasanStatusTertutupUntukBukanAdmin()
    {
        var bukanAdmin = await AkunAsync(UserRole.Klien);

        var jawaban = await bukanAdmin.GetAsync("/api/admin/orders/ringkasan-status");

        Assert.Equal(HttpStatusCode.Forbidden, jawaban.StatusCode);
    }

    [Fact]
    public async Task RingkasanBulananMenghitungOrderBulanIni()
    {
        var klien = await AkunAsync(UserRole.Klien);
        var admin = await AkunAsync(UserRole.Admin);

        // Selisih, bukan angka mutlak, dengan alasan yang sama seperti ringkasan status:
        // basis data kelas ini dipakai bersama tes lain.
        var bulan = BulanIni();
        var sebelum = (await BulananAsync(admin)).Single(b => b.Bulan == bulan);

        var selesai = await PermintaanJalurBAsync(klien);
        var batal = await PermintaanJalurBAsync(klien);

        using (var lingkup = pabrik.Services.CreateScope())
        {
            var db = lingkup.ServiceProvider.GetRequiredService<AppDbContext>();
            (await db.Orders.SingleAsync(o => o.Id == selesai.Id)).Status = OrderStatus.Selesai;
            (await db.Orders.SingleAsync(o => o.Id == batal.Id)).Status = OrderStatus.Batal;
            await db.SaveChangesAsync();
        }

        var sesudah = (await BulananAsync(admin)).Single(b => b.Bulan == bulan);

        Assert.Equal(sebelum.Total + 2, sesudah.Total);
        Assert.Equal(
            Jumlah(sesudah, OrderStatus.Selesai),
            Jumlah(sebelum, OrderStatus.Selesai) + 1);
        Assert.Equal(
            Jumlah(sesudah, OrderStatus.Batal),
            Jumlah(sebelum, OrderStatus.Batal) + 1);
    }

    [Fact]
    public async Task RingkasanBulananMenyertakanBulanTanpaOrderDanBerurutan()
    {
        var admin = await AkunAsync(UserRole.Admin);

        var baris = await BulananAsync(admin, bulan: 3);

        Assert.Equal(3, baris.Count);
        Assert.All(baris, b =>
        {
            Assert.Matches(@"^\d{4}-\d{2}$", b.Bulan);
            // Total adalah jumlah rinciannya, bukan angka lain yang kebetulan berdekatan.
            Assert.Equal(b.PerStatus.Sum(s => s.Jumlah), b.Total);
            Assert.All(b.PerStatus, s => Assert.True(s.Jumlah > 0));
        });

        // Bulan berjalan di ujung, dan urutannya menaik seperti sumbu-x diagramnya.
        Assert.Equal(BulanIni(), baris[^1].Bulan);
        Assert.Equal(baris.Select(b => b.Bulan).OrderBy(b => b, StringComparer.Ordinal), baris.Select(b => b.Bulan));
    }

    [Fact]
    public async Task RingkasanBulananTertutupUntukBukanAdmin()
    {
        var bukanAdmin = await AkunAsync(UserRole.Klien);

        var jawaban = await bukanAdmin.GetAsync("/api/admin/orders/ringkasan-bulanan");

        Assert.Equal(HttpStatusCode.Forbidden, jawaban.StatusCode);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(25)]
    public async Task RingkasanBulananMenolakRentangDiLuarBatas(int bulan)
    {
        var admin = await AkunAsync(UserRole.Admin);

        var jawaban = await admin.GetAsync($"/api/admin/orders/ringkasan-bulanan?bulan={bulan}");

        Assert.Equal(HttpStatusCode.BadRequest, jawaban.StatusCode);
    }

    private static int Jumlah(RingkasanBulananOrderResponse bulan, OrderStatus status) =>
        bulan.PerStatus.SingleOrDefault(s => s.Status == status)?.Jumlah ?? 0;


    [Fact]
    public async Task PermintaanJalurBMunculDiDaftarAdmin()
    {
        var klien = await AkunAsync(UserRole.Klien);
        var admin = await AkunAsync(UserRole.Admin);
        var order = await PermintaanJalurBAsync(klien);

        var halaman = await DaftarAsync(admin, $"status={nameof(OrderStatus.Permintaan)}&ukuran=100");

        Assert.Contains(halaman!.Isi, o => o.Id == order.Id);
    }

    [Fact]
    public async Task OrderTetapDiPermintaanSelamaBelumAdaTawaranYangDisetujui()
    {
        // Beda dari alur admin yang lama: order Jalur B tetap berstatus Permintaan selama
        // masih menerima tawaran, tidak peduli sudah berapa banyak runner yang menawar.
        // Statusnya cuma berubah begitu klien menyetujui salah satu tawaran itu.
        var klien = await AkunAsync(UserRole.Klien);
        var runner = await AkunAsync(UserRole.Runner);
        var admin = await AkunAsync(UserRole.Admin);
        var order = await PermintaanJalurBAsync(klien);

        (await runner.PostAsJsonAsync($"/api/orders/{order.Id}/penawaran", new
        {
            Harga = 150000m,
            EstimasiDurasiMenit = 120,
            JadwalMulai = DateTime.UtcNow.AddDays(1),
        })).EnsureSuccessStatusCode();

        var halaman = await DaftarAsync(admin, $"status={nameof(OrderStatus.Permintaan)}&ukuran=100");

        Assert.Contains(halaman!.Isi, o => o.Id == order.Id);
    }

    [Fact]
    public async Task OrderYangSudahDisetujuiKeluarDariDaftarPermintaan()
    {
        // Begitu klien memilih satu tawaran, ordernya pindah status dan tidak lagi muncul
        // di saringan "menunggu tawaran".
        var klien = await AkunAsync(UserRole.Klien);
        var runner = await AkunAsync(UserRole.Runner);
        var admin = await AkunAsync(UserRole.Admin);
        var order = await PermintaanJalurBAsync(klien);

        var ditawar = await runner.PostAsJsonAsync($"/api/orders/{order.Id}/penawaran", new
        {
            Harga = 150000m,
            EstimasiDurasiMenit = 120,
            JadwalMulai = DateTime.UtcNow.AddDays(1),
        });
        ditawar.EnsureSuccessStatusCode();
        var penawaranId = (await ditawar.Content.ReadFromJsonAsync<OrderResponse>())!
            .Penawaran.Single().Id;

        (await klien.PostAsync($"/api/orders/{order.Id}/penawaran/{penawaranId}/setujui", null))
            .EnsureSuccessStatusCode();

        var halaman = await DaftarAsync(admin, $"status={nameof(OrderStatus.Permintaan)}&ukuran=100");

        Assert.DoesNotContain(halaman!.Isi, o => o.Id == order.Id);
    }

    [Fact]
    public async Task PenyaringStatusMenyaringSungguhan()
    {
        var klien = await AkunAsync(UserRole.Klien);
        var admin = await AkunAsync(UserRole.Admin);
        await PermintaanJalurBAsync(klien);

        var halaman = await DaftarAsync(admin, $"status={nameof(OrderStatus.Permintaan)}&ukuran=100");

        Assert.All(halaman!.Isi, o => Assert.Equal(nameof(OrderStatus.Permintaan), o.Status));
    }

    [Fact]
    public async Task TanpaPenyaringStatusSeluruhOrderIkut()
    {
        // Admin memakai daftar yang sama untuk menelusuri keluhan, dan yang dikeluhkan
        // biasanya order yang sudah lewat antrean penawaran.
        var klien = await AkunAsync(UserRole.Klien);
        var admin = await AkunAsync(UserRole.Admin);
        var permintaan = await PermintaanJalurBAsync(klien);

        var dibuat = await klien.PostAsJsonAsync("/api/orders/jalur-a", new
        {
            ServiceType = nameof(ServiceType.AnterJemput),
            JarakKm = 3.0,
        });
        dibuat.EnsureSuccessStatusCode();
        var jalurA = (await dibuat.Content.ReadFromJsonAsync<BuatOrderResponse>())!.Order;

        var halaman = await DaftarAsync(admin, "ukuran=100");

        Assert.Contains(halaman!.Isi, o => o.Id == permintaan.Id);
        Assert.Contains(halaman.Isi, o => o.Id == jalurA.Id);
    }

    [Fact]
    public async Task BarisnyaSelengkapDaftarOrderLain()
    {
        // Bentuknya sengaja OrderResponse yang sama, bukan ringkasan tersendiri. Dashboard
        // yang menampilkan antrean butuh nama pemesan dan deskripsinya untuk memutuskan
        // harga, dan bentuk kedua yang khusus admin adalah tempat kedua yang bisa ketinggalan
        // saat ada field baru.
        var klien = await AkunAsync(UserRole.Klien);
        var admin = await AkunAsync(UserRole.Admin);
        var order = await PermintaanJalurBAsync(klien);

        var halaman = await DaftarAsync(admin, $"status={nameof(OrderStatus.Permintaan)}&ukuran=100");
        var baris = halaman!.Isi.Single(o => o.Id == order.Id);

        Assert.False(string.IsNullOrWhiteSpace(baris.NamaKlien));
        Assert.Equal("Kos dua kamar, sudah lama tidak disapu.", baris.Deskripsi);
        Assert.Equal(nameof(OrderTrack.JalurB), baris.Track);
    }

    // --- Halaman ---

    [Fact]
    public async Task UkuranHalamanMembatasiBarisYangTerkirim()
    {
        var klien = await AkunAsync(UserRole.Klien);
        var admin = await AkunAsync(UserRole.Admin);
        for (var i = 0; i < 3; i++) await PermintaanJalurBAsync(klien);

        var halaman = await DaftarAsync(admin, $"status={nameof(OrderStatus.Permintaan)}&ukuran=2");

        Assert.Equal(2, halaman!.Isi.Count);
        Assert.Equal(2, halaman.UkuranHalaman);
        Assert.Equal(1, halaman.Halaman);
    }

    [Fact]
    public async Task TotalMenyebutSeluruhnyaBukanCumaYangTerkirim()
    {
        // Angka inilah alasan jawabannya dibungkus, bukan dikirim sebagai larik telanjang.
        // Tanpanya, "menunggu penawaran: 2" yang ternyata cuma isi satu halaman terbaca
        // sebagai kabar baik justru saat antreannya sedang menumpuk.
        var klien = await AkunAsync(UserRole.Klien);
        var admin = await AkunAsync(UserRole.Admin);
        var sebelum = (await DaftarAsync(admin, $"status={nameof(OrderStatus.Permintaan)}&ukuran=1"))!.Total;
        for (var i = 0; i < 3; i++) await PermintaanJalurBAsync(klien);

        var halaman = await DaftarAsync(admin, $"status={nameof(OrderStatus.Permintaan)}&ukuran=1");

        Assert.Single(halaman!.Isi);
        Assert.Equal(sebelum + 3, halaman.Total);
    }

    [Fact]
    public async Task HalamanKeduaBerisiBarisYangBerbeda()
    {
        var klien = await AkunAsync(UserRole.Klien);
        var admin = await AkunAsync(UserRole.Admin);
        for (var i = 0; i < 4; i++) await PermintaanJalurBAsync(klien);

        var kueri = $"status={nameof(OrderStatus.Permintaan)}&ukuran=2";
        var pertama = await DaftarAsync(admin, $"{kueri}&halaman=1");
        var kedua = await DaftarAsync(admin, $"{kueri}&halaman=2");

        Assert.Empty(pertama!.Isi.Select(o => o.Id).Intersect(kedua!.Isi.Select(o => o.Id)));
    }

    [Fact]
    public async Task TotalHalamanDihitungDenganPembulatanKeAtas()
    {
        var admin = await AkunAsync(UserRole.Admin);

        var halaman = await DaftarAsync(admin, "ukuran=3");

        Assert.Equal((int)Math.Ceiling(halaman!.Total / 3.0), halaman.TotalHalaman);
    }

    [Theory]
    [InlineData("ukuran=0")]
    [InlineData("ukuran=101")]
    [InlineData("halaman=0")]
    [InlineData("halaman=-1")]
    public async Task PermintaanHalamanYangTidakMasukAkalDitolak(string kueri)
    {
        // Ditolak, bukan dijepit diam-diam. Pemanggil yang meminta seribu baris lalu menerima
        // seratus akan mengira ia sudah menerima semuanya.
        var admin = await AkunAsync(UserRole.Admin);

        var jawaban = await admin.GetAsync($"/api/admin/orders?{kueri}");

        Assert.Equal(HttpStatusCode.BadRequest, jawaban.StatusCode);
    }

    [Fact]
    public async Task TanpaUkuranMemakaiBawaan()
    {
        var admin = await AkunAsync(UserRole.Admin);

        var halaman = await DaftarAsync(admin, string.Empty);

        Assert.Equal(BatasHalaman.Bawaan, halaman!.UkuranHalaman);
        Assert.True(halaman.Isi.Count <= BatasHalaman.Bawaan);
    }
}
