using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using System.Globalization;
using UpnvjSuruh.Api.Auth;
using UpnvjSuruh.Api.Contracts;
using UpnvjSuruh.Api.Data;
using UpnvjSuruh.Api.Domain;
using UpnvjSuruh.Api.Hubs;
using UpnvjSuruh.Api.Notifikasi;

namespace UpnvjSuruh.Api.Controllers;

/// <summary>
/// Daftar order dari sudut pandang admin.
/// </summary>
/// <remarks>
/// Admin tidak lagi menentukan harga Jalur B, itu sekarang urusan tawar-menawar langsung
/// antara klien dan runner. Yang tersisa untuk admin murni memantau: melihat semua order
/// yang berjalan, disaring statusnya, tanpa perlu tahu id-nya lebih dulu, supaya order yang
/// macet atau penawaran yang janggal tetap kelihatan tanpa admin harus menebak-nebak id
/// mana yang perlu diperiksa.
///
/// Terpisah dari OrdersController karena pertanyaannya memang berbeda. Yang di sana selalu
/// "order milik siapa": pemesannya melihat ordernya sendiri, runner melihat yang ia pegang.
/// Yang di sini "order yang mana", tanpa hubungan kepemilikan sama sekali, dan itu justru
/// yang membuatnya berbahaya kalau penjagaannya meleset satu baris. Menaruhnya di controller
/// yang seluruh isinya dijaga peran admin membuat penjagaan itu tidak bergantung pada satu
/// atribut yang bisa hilang saat penyuntingan.
/// </remarks>
[ApiController]
[Route("api/admin/orders")]
[Authorize(Roles = Peran.Admin)]
public class AdminOrderController(
    AppDbContext db,
    IHubContext<OrderHub> hub,
    PengabarOrder pengabar,
    ILogger<AdminOrderController> log) : ControllerBase
{
    /// <summary>Seluruh perpindahan status yang pernah dialami satu order.</summary>
    /// <remarks>
    /// Pembaca untuk ledger yang dibuat bersama <see cref="OrderStatusChange"/>. Tanpa ini
    /// tabelnya cuma bisa ditanya lewat klien basis data, dan catatan yang mengharuskan
    /// orang membuka psql untuk membacanya adalah catatan yang tidak akan dibaca.
    ///
    /// Diurutkan dari yang terlama, kebalikan dari riwayat peran dan penangguhan. Keduanya
    /// menjawab "apa yang terakhir terjadi pada akun ini", jadi yang terbaru di atas. Yang
    /// ini menjawab "bagaimana order ini sampai di keadaannya sekarang", dan cerita dibaca
    /// dari awal.
    ///
    /// Tanpa halaman, sengaja. Satu order punya paling banyak segelintir perpindahan --
    /// order paling berliku pun berhenti di angka belasan -- jadi memotongnya per halaman
    /// cuma menambah satu bolak-balik untuk daftar yang tidak pernah panjang.
    /// </remarks>
    [HttpGet("{id:guid}/riwayat-status")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<IReadOnlyList<PerubahanStatusOrderResponse>>> RiwayatStatus(
        Guid id,
        CancellationToken batal)
    {
        // Ordernya diperiksa lebih dulu, supaya id yang tidak ada dijawab 404 alih-alih
        // daftar kosong. Daftar kosong berarti "ordernya ada tapi belum pernah berpindah",
        // dan itu jawaban yang berbeda.
        if (!await db.Orders.AnyAsync(o => o.Id == id, batal)) return NotFound();

        var riwayat = await db.OrderStatusChanges
            .Where(p => p.OrderId == id)
            .OrderBy(p => p.ChangedAt)
            .ThenBy(p => p.Id)
            .Select(p => new
            {
                Baris = p,
                NamaPemicu = db.Users
                    .Where(u => u.Id == p.ChangedByUserId)
                    .Select(u => u.Name)
                    .FirstOrDefault(),
            })
            .ToListAsync(batal);

        return Ok(riwayat
            .Select(b => PerubahanStatusOrderResponse.Dari(b.Baris, b.NamaPemicu))
            .ToList());
    }

    /// <summary>Order yang ada di sistem, disaring status dan dipotong per halaman.</summary>
    [HttpGet]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<HalamanResponse<OrderResponse>>> Daftar(
        [FromQuery] PermintaanDaftarOrder permintaan,
        CancellationToken batal)
    {
        var kueri = db.Orders.AsQueryable();

        if (permintaan.Status is { } status)
        {
            kueri = kueri.Where(o => o.Status == status);
        }

        // Satu-satunya antrean di dashboard ini yang isinya menuntut jawaban, bukan sekadar
        // ditonton: di ujungnya ada uang yang dikembalikan atau tidak, dan klien yang sedang
        // menunggu jawabannya. Tanpa penyaring ini admin harus memindai seluruh daftar order
        // untuk menemukan yang mana yang sedang bertanya.
        if (permintaan.MintaBatal == true)
        {
            kueri = kueri.Where(o => o.CancellationRequestedAt != null);
        }

        // Disaring di basis data, bukan sesudah halamannya terpotong. Menyaring di sisi sini
        // berarti "5 order macet" yang sebenarnya berarti "5 di antara dua puluh yang muat di
        // halaman ini", dan yang berada di halaman berikutnya tidak pernah ditemukan siapa pun.
        if (permintaan.Macet == true)
        {
            kueri = kueri.Where(OrderMacet.Ekspresi(DateTime.UtcNow));
        }

        // Dihitung sebelum dipotong, jadi angkanya menyebut seluruh yang cocok, bukan yang
        // muat di halaman ini. Itulah satu-satunya angka yang berguna bagi yang membacanya:
        // "menunggu penawaran: 20" yang ternyata cuma isi satu halaman adalah kabar yang
        // menyesatkan justru ketika antreannya sedang menumpuk.
        var total = await kueri.CountAsync(batal);

        var orders = await kueri
            .Include(o => o.RunnerAssignments)
            .ThenInclude(a => a.Runner)
            .Include(o => o.Offers)
            .ThenInclude(f => f.CreatedByRunner)
            .Include(o => o.Client)
            // Terbaru di atas, sama seperti seluruh daftar order lain di API ini.
            //
            // Untuk antrean penawaran, yang paling lama menunggu di atas sebenarnya lebih
            // masuk akal. Tapi urutan yang berubah menurut penyaringnya adalah aturan
            // tersembunyi: dua permintaan yang cuma beda satu parameter menjawab dengan
            // urutan berbeda tanpa ada yang menyebutkannya. Kalau nanti antreannya cukup
            // panjang sampai ada yang terlantar di halaman belakang, yang ditambahkan adalah
            // parameter urutan yang disebut terang-terangan, bukan kelakuan diam-diam.
            .OrderByDescending(o => o.CreatedAt)
            .ThenByDescending(o => o.Id)
            .Skip(permintaan.Dilewati)
            .Take(permintaan.Ukuran)
            .ToListAsync(batal);

        var pemanggil = User.Id();
        var admin = User.Punya(Peran.Admin);
        var idOrder = orders.Select(o => o.Id).ToList();
        var jumlahPesan = await db.JumlahPesanAsync(idOrder, pemanggil, admin, batal);
        var belumDibaca = await db.JumlahBelumDibacaAsync(idOrder, pemanggil, admin, batal);

        return Ok(new HalamanResponse<OrderResponse>(
            [.. orders.Select(o => OrderResponse.Dari(
                o,
                o.Client?.Name ?? "Klien",
                jumlahPesan.GetValueOrDefault(o.Id),
                belumDibaca.GetValueOrDefault(o.Id)))],
            total,
            permintaan.Halaman,
            permintaan.Ukuran));
    }

    /// <summary>
    /// Berapa order yang sedang berada di setiap status, untuk diagram di dashboard.
    /// </summary>
    /// <remarks>
    /// Dihitung di basis data dari SELURUH order, bukan dari baris yang sedang tampil. Daftar
    /// di layar dipotong per halaman dan bisa sedang disaring statusnya; diagram ini menjawab
    /// pertanyaan yang berbeda: "dari semua order yang ada, berapa yang selesai, berapa yang
    /// batal". Menghitungnya dari halaman yang terlihat akan membuat angkanya berubah setiap
    /// kali admin mengganti penyaring, padahal keadaannya tidak berubah.
    /// </remarks>
    [HttpGet("ringkasan-status")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<RingkasanStatusOrderResponse>>> RingkasanStatus(
        CancellationToken batal)
    {
        var jumlah = await db.Orders
            .GroupBy(o => o.Status)
            .Select(g => new { Status = g.Key, Jumlah = g.Count() })
            .ToListAsync(batal);

        // Diurutkan menurut nilai enum, yaitu urutan perjalanan sebuah order, bukan menurut
        // jumlahnya. Urutan yang berubah mengikuti angkanya membuat admin sulit menemukan
        // status yang sama di dua kali buka.
        return Ok(jumlah
            .OrderBy(j => j.Status)
            .Select(j => new RingkasanStatusOrderResponse(j.Status, j.Jumlah))
            .ToList());
    }

    /// <summary>
    /// Berapa order yang masuk pada setiap bulan, untuk diagram tren di dashboard.
    /// </summary>
    /// <remarks>
    /// Sama seperti <see cref="RingkasanStatus"/>, dihitung dari seluruh order dan bukan dari
    /// baris yang sedang tampil, supaya angkanya tidak berubah saat penyaring diganti.
    ///
    /// Bulan yang tidak punya order tetap dikirim dengan total nol. Itu bukan pemborosan:
    /// tanpa bulan kosong, garis tren akan melompat dari Maret ke Juni seolah tidak ada
    /// waktu di antaranya, dan sumbu-x yang bolong justru menyembunyikan bulan-bulan sepi
    /// yang biasanya sedang ingin dilihat admin.
    ///
    /// Bulan dihitung dalam UTC, sama dengan seluruh waktu yang disimpan basis data ini.
    /// Order yang masuk beberapa jam setelah tengah malam WIB bisa jatuh ke bulan UTC
    /// sebelumnya; itu batas yang diterima selama seluruh sistem memakai satu acuan waktu.
    /// </remarks>
    [HttpGet("ringkasan-bulanan")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<RingkasanBulananOrderResponse>>> RingkasanBulanan(
        [FromQuery] PermintaanRingkasanBulanan permintaan,
        CancellationToken batal)
    {
        var sekarang = DateTime.UtcNow;
        var bulanIni = new DateTime(sekarang.Year, sekarang.Month, 1, 0, 0, 0, DateTimeKind.Utc);
        var mulai = bulanIni.AddMonths(-(permintaan.Bulan - 1));

        var hitungan = await db.Orders
            .Where(o => o.CreatedAt >= mulai)
            .GroupBy(o => new { o.Status, o.CreatedAt.Year, o.CreatedAt.Month })
            .Select(g => new
            {
                g.Key.Status,
                g.Key.Year,
                g.Key.Month,
                Jumlah = g.Count(),
            })
            .ToListAsync(batal);

        // Bulan dibuat dari rentang yang diminta, bukan dari hasil GroupBy, supaya bulan
        // tanpa order tetap muncul dalam urutan yang benar.
        var hasil = Enumerable.Range(0, permintaan.Bulan)
            .Select(i => mulai.AddMonths(i))
            .Select(bulan =>
            {
                var perStatus = hitungan
                    .Where(h => h.Year == bulan.Year && h.Month == bulan.Month)
                    .OrderBy(h => h.Status)
                    .Select(h => new RingkasanStatusOrderResponse(h.Status, h.Jumlah))
                    .ToList();

                return new RingkasanBulananOrderResponse(
                    bulan.ToString("yyyy-MM", CultureInfo.InvariantCulture),
                    perStatus.Sum(s => s.Jumlah),
                    perStatus);
            })
            .ToList();

        return Ok(hasil);
    }

    /// <summary>
    /// Membatalkan order yang sudah dibayar, sekaligus mencatat pengembalian dananya.
    /// </summary>
    /// <remarks>
    /// Ini bukan endpoint batal yang sudah ada di <c>OrdersController</c>. Yang di sana
    /// sengaja menolak order yang <c>PaidAt</c>-nya sudah terisi, persis dengan pesan
    /// "harus lewat admin" — inilah jalur itu. Order yang BELUM dibayar tetap dibatalkan
    /// lewat endpoint klien biasa; endpoint ini menjawab 400 kalau dipanggil untuk order
    /// yang belum ada uangnya, supaya admin tidak menduga ada dua jalan pembatalan yang
    /// tumpang tindih.
    ///
    /// Pengembaliannya cuma catatan pembukuan (lihat <see cref="PaymentStatus.Dikembalikan"/>),
    /// bukan panggilan ke gateway sungguhan: capstone ini berjalan di sandbox (rencana bagian
    /// 6), jadi tidak ada uang sungguhan yang perlu ditarik balik lewat API mana pun. Begitu
    /// mitra mengaktifkan mode produksi, di sinilah panggilan refund gateway sungguhan akan
    /// ditambahkan, tanpa mengubah bentuk endpoint ini.
    /// </remarks>
    [EnableRateLimiting(BatasLaju.KebijakanTulis)]
    [HttpPost("{id:guid}/batalkan")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<OrderResponse>> Batalkan(
        Guid id,
        BatalkanOrderRequest permintaan,
        CancellationToken batal)
    {
        if (!IdempotensiAdmin.CobaBacaKey(Request, out var key))
        {
            return IdempotensiAdmin.KeyTidakValid();
        }

        var adminId = User.Id();
        var requestHash = key is null ? null : IdempotensiOrder.HashAdmin(
            "BATAL_ADMIN", id.ToString("D"), permintaan.Alasan.Trim());
        if (key is not null)
        {
            var sebelumnya = await db.IdempotensiAksiAdmin.AsNoTracking()
                .SingleOrDefaultAsync(i => i.Key == key, batal);
            if (sebelumnya is not null)
            {
                if (sebelumnya.AdminId != adminId || sebelumnya.Operation != "BATAL_ADMIN" ||
                    sebelumnya.RequestHash != requestHash) return IdempotensiAdmin.Konflik();
                var responsLama = IdempotensiOrder.BacaRespons<OrderResponse>(sebelumnya);
                return responsLama is null ? Problem(statusCode: 500) : Ok(responsLama);
            }
        }

        var order = await db.Orders
            .Include(o => o.Payments)
            .Include(o => o.RunnerAssignments)
            .ThenInclude(a => a.Runner)
            .Include(o => o.Offers)
            .ThenInclude(f => f.CreatedByRunner)
            .Include(o => o.Client)
            .SingleOrDefaultAsync(o => o.Id == id, batal);

        if (order is null) return NotFound();

        if (!order.Status.Aktif())
        {
            return BadRequest(new ProblemDetails
            {
                Title = "Order sudah berakhir",
                Detail = $"Order ini sudah {order.Status}.",
                Status = StatusCodes.Status400BadRequest,
            });
        }

        if (order.PaidAt is null)
        {
            return BadRequest(new ProblemDetails
            {
                Title = "Order ini belum dibayar",
                Detail = "Order yang belum dibayar dibatalkan lewat endpoint order biasa "
                         + "(POST /api/orders/{id}/batal), bukan lewat sini. Endpoint ini "
                         + "khusus order yang sudah ada uangnya, dan karena itu perlu "
                         + "dicatat pengembaliannya.",
                Status = StatusCodes.Status400BadRequest,
            });
        }

        var pembayaranLunas = order.Payments.SingleOrDefault(p => p.Status == PaymentStatus.Berhasil);
        if (pembayaranLunas is null)
        {
            // Tidak seharusnya terjadi: PaidAt cuma diisi PenyelesaiPembayaran bersamaan
            // dengan menandai satu transaksi Berhasil. Dicatat, bukan dilempar, karena
            // ordernya tetap harus bisa dibatalkan biar tidak menggantung selamanya sambil
            // menunggu data yang sudah janggal ini diperiksa.
            log.LogError(
                "Order {OrderId} punya PaidAt tapi tidak ada transaksi Berhasil.", order.Id);
        }
        else
        {
            pembayaranLunas.Status = PaymentStatus.Dikembalikan;
            pembayaranLunas.RefundedAt = DateTime.UtcNow;
            pembayaranLunas.RefundedByAdminId = adminId;
            pembayaranLunas.RefundReason = permintaan.Alasan.Trim();
        }

        // Transaksi lain yang masih menunggu (mustahil dalam keadaan normal karena index
        // unik parsial di Payments membatasi satu order ke satu transaksi Pending sekaligus,
        // tapi order yang sudah lunas bisa saja punya percobaan lama yang belum sempat
        // hangus) ikut dimatikan, sama seperti pembatalan order biasa.
        foreach (var pembayaran in order.Payments.Where(p => p.Menunggu))
        {
            pembayaran.Status = PaymentStatus.Gagal;
        }

        var perpindahan = OrderStatusChange.Catat(order, OrderStatus.Batal, adminId);
        db.OrderStatusChanges.Add(perpindahan);
        foreach (var tugas in order.RunnerAssignments) tugas.HapusLokasi();

        // Permintaan yang sedang menunggu (kalau pembatalan ini memang menjawabnya) ikut
        // diturunkan benderanya. Membiarkannya berarti order yang sudah batal tetap terhitung
        // sebagai menunggu keputusan di dashboard, dan angka antrean yang tidak pernah
        // berkurang adalah angka yang berhenti dibaca orang.
        order.CancellationRequestedAt = null;

        await using var transaksi = await db.Database.BeginTransactionAsync(batal);
        OrderResponse? respons = null;
        try
        {
            await db.SaveChangesAsync(batal);
            respons = await OrderResponse.DariAsync(db, order, adminId, User.Punya(Peran.Admin), batal);
            if (key is not null)
            {
                db.IdempotensiAksiAdmin.Add(new IdempotensiAksiAdmin
                {
                    Key = key,
                    AdminId = adminId,
                    Operation = "BATAL_ADMIN",
                    RequestHash = requestHash!,
                    ResponseJson = IdempotensiOrder.SimpanRespons(respons),
                });
                await db.SaveChangesAsync(batal);
            }

            await transaksi.CommitAsync(batal);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Conflict(new ProblemDetails
            {
                Title = "Order berubah bersamaan",
                Detail = "Muat ulang order sebelum mencoba lagi.",
                Status = StatusCodes.Status409Conflict,
            });
        }
        catch (DbUpdateException galat) when (key is not null && GalatDb.Bentrok(galat))
        {
            await transaksi.RollbackAsync(batal);
            db.ChangeTracker.Clear();
            var sebelumnya = await db.IdempotensiAksiAdmin.AsNoTracking()
                .SingleOrDefaultAsync(i => i.Key == key, batal);
            if (sebelumnya is null) throw;
            if (sebelumnya.AdminId != adminId || sebelumnya.Operation != "BATAL_ADMIN" ||
                sebelumnya.RequestHash != requestHash) return IdempotensiAdmin.Konflik();
            var responsLama = IdempotensiOrder.BacaRespons<OrderResponse>(sebelumnya);
            return responsLama is null ? Problem(statusCode: 500) : Ok(responsLama);
        }

        await hub.BeriTahuPerubahanOrderAsync(order.Id, batal);
        await pengabar.KabarkanAsync(perpindahan, batal);

        return Ok(respons);
    }

    /// <summary>
    /// Admin menolak permintaan pembatalan dari klien: ordernya tetap berjalan.
    /// </summary>
    /// <remarks>
    /// Jawaban "tidak" harus punya jalannya sendiri, bukan cuma dibiarkan menggantung.
    /// Tanpa endpoint ini, benderanya menempel selamanya pada order yang tetap dikerjakan,
    /// dashboard terus menghitungnya sebagai menunggu keputusan, dan klien tidak pernah tahu
    /// permintaannya sudah dibaca.
    ///
    /// Alasannya masuk ke percakapan ordernya sebagai pesan dari admin, mengikuti pola yang
    /// sama dengan permintaannya sendiri. Klien membaca jawabannya di tempat ia menuliskan
    /// pertanyaannya, bukan di layar lain yang harus ia temukan sendiri.
    /// </remarks>
    [EnableRateLimiting(BatasLaju.KebijakanTulis)]
    [HttpPost("{id:guid}/tolak-pembatalan")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<OrderResponse>> TolakPembatalan(
        Guid id,
        TolakPembatalanRequest permintaan,
        CancellationToken batal)
    {
        if (!IdempotensiAdmin.CobaBacaKey(Request, out var key))
        {
            return IdempotensiAdmin.KeyTidakValid();
        }

        var adminId = User.Id();
        var requestHash = key is null ? null : IdempotensiOrder.HashAdmin(
            "TOLAK_BATAL", id.ToString("D"), permintaan.Alasan.Trim());
        if (key is not null)
        {
            var sebelumnya = await db.IdempotensiAksiAdmin.AsNoTracking()
                .SingleOrDefaultAsync(i => i.Key == key, batal);
            if (sebelumnya is not null)
            {
                if (sebelumnya.AdminId != adminId || sebelumnya.Operation != "TOLAK_BATAL" ||
                    sebelumnya.RequestHash != requestHash) return IdempotensiAdmin.Konflik();
                var responsLama = IdempotensiOrder.BacaRespons<OrderResponse>(sebelumnya);
                return responsLama is null ? Problem(statusCode: 500) : Ok(responsLama);
            }
        }

        var order = await db.Orders
            .Include(o => o.RunnerAssignments)
            .ThenInclude(a => a.Runner)
            .Include(o => o.Offers)
            .ThenInclude(f => f.CreatedByRunner)
            .Include(o => o.Client)
            .SingleOrDefaultAsync(o => o.Id == id, batal);

        if (order is null) return NotFound();

        if (order.CancellationRequestedAt is null)
        {
            return BadRequest(new ProblemDetails
            {
                Title = "Tidak ada permintaan pembatalan",
                Detail = "Order ini tidak sedang menunggu keputusan pembatalan.",
                Status = StatusCodes.Status400BadRequest,
            });
        }

        order.CancellationRequestedAt = null;

        db.OrderMessages.Add(new OrderMessage
        {
            OrderId = order.Id,
            SenderId = adminId,
            SenderRole = UserRole.Admin,
            Text = permintaan.Alasan.Trim(),
        });

        await using var transaksi = await db.Database.BeginTransactionAsync(batal);
        OrderResponse? respons = null;
        try
        {
            await db.SaveChangesAsync(batal);
            respons = await OrderResponse.DariAsync(db, order, adminId, User.Punya(Peran.Admin), batal);
            if (key is not null)
            {
                db.IdempotensiAksiAdmin.Add(new IdempotensiAksiAdmin
                {
                    Key = key,
                    AdminId = adminId,
                    Operation = "TOLAK_BATAL",
                    RequestHash = requestHash!,
                    ResponseJson = IdempotensiOrder.SimpanRespons(respons),
                });
                await db.SaveChangesAsync(batal);
            }

            await transaksi.CommitAsync(batal);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Conflict(new ProblemDetails
            {
                Title = "Order berubah bersamaan",
                Detail = "Muat ulang order sebelum mencoba lagi.",
                Status = StatusCodes.Status409Conflict,
            });
        }
        catch (DbUpdateException galat) when (key is not null && GalatDb.Bentrok(galat))
        {
            await transaksi.RollbackAsync(batal);
            db.ChangeTracker.Clear();
            var sebelumnya = await db.IdempotensiAksiAdmin.AsNoTracking()
                .SingleOrDefaultAsync(i => i.Key == key, batal);
            if (sebelumnya is null) throw;
            if (sebelumnya.AdminId != adminId || sebelumnya.Operation != "TOLAK_BATAL" ||
                sebelumnya.RequestHash != requestHash) return IdempotensiAdmin.Konflik();
            var responsLama = IdempotensiOrder.BacaRespons<OrderResponse>(sebelumnya);
            return responsLama is null ? Problem(statusCode: 500) : Ok(responsLama);
        }

        await hub.BeriTahuPerubahanOrderAsync(order.Id, batal);

        return Ok(respons);
    }
}
