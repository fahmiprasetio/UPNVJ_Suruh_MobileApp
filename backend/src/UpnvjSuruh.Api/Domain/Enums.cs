namespace UpnvjSuruh.Api.Domain;

public enum UserRole
{
    Klien,
    Runner,
    Admin
}

/// <summary>
/// Tahap verifikasi akun mahasiswa lewat foto KTM.
/// </summary>
/// <remarks>
/// <see cref="Disetujui"/> sengaja bernilai 0: akun yang sudah ada sebelum verifikasi KTM
/// berlaku (admin, runner, akun uji) otomatis dianggap sudah disetujui oleh nilai bawaan
/// kolomnya, tanpa skrip perbaikan data. Pendaftaran baru selalu menulis
/// <see cref="Menunggu"/> secara eksplisit.
/// </remarks>
public enum StatusVerifikasi
{
    Disetujui = 0,
    Menunggu = 1,
    Ditolak = 2,
}

public enum ServiceType
{
    AnterJemput,
    JastipMakanan,
    JastipBarang,
    BantuPindahKos,
    BersihKos,
    BersihKamarMandi,
    PermintaanLain
}

public enum OrderTrack
{
    JalurA,
    JalurB
}

public enum MovingVehicleType
{
    Motor,
    Mobil,
    Pickup
}

public enum OrderStatus
{
    Permintaan,

    /// <summary>
    /// Tidak lagi diproduksi sejak Jalur B pindah ke tawar-menawar banyak-runner: order
    /// tetap <see cref="Permintaan"/> selama masih menerima penawaran, karena bisa ada lebih
    /// dari satu penawaran menunggu sekaligus, bukan satu penawaran tunggal yang menggantung
    /// jawaban klien. Dibiarkan di enum ini (bukan dihapus) supaya nilai numerik anggota
    /// sesudahnya, yang sudah tersimpan di baris-baris lama, tidak ikut bergeser artinya, dan
    /// supaya sisi mobile yang masih menyebut nilai ini tidak perlu ikut diubah dalam
    /// perbaikan ini.
    /// </summary>
    MenungguPersetujuanKlien,
    MenungguPembayaran,
    MencariRunner,
    Dikerjakan,
    Selesai,
    Batal
}

public enum OfferStatus
{
    Pending,
    Disetujui,
    Ditolak,
    DinegoUlang,

    /// <summary>
    /// Ditutup otomatis oleh sistem karena klien memilih penawaran runner lain.
    ///
    /// Beda dari <see cref="Ditolak"/>: yang itu klien sendiri yang menolak penawaran ini
    /// secara spesifik. Ini terjadi tanpa klien menyentuh penawaran ini sama sekali, jadi
    /// runner yang bersangkutan perlu tahu bedanya, "kamu ditolak" dan "klien sudah pilih
    /// orang lain" adalah kabar yang beda.
    /// </summary>
    Ditutup,

    /// <summary>
    /// Ditarik kembali oleh runner yang membuatnya, sebelum klien menjawabnya.
    ///
    /// Beda dari <see cref="Ditolak"/> dan <see cref="Ditutup"/>, yang keduanya keputusan
    /// klien. Ini satu-satunya jalan keluar yang dimiliki runner atas penawarannya sendiri,
    /// dan alasan utamanya sederhana: salah ketik. Penawaran mengunci harga order begitu
    /// klien menyetujuinya, jadi angka yang tertulis satu digit kurang mengikat runner ke
    /// pekerjaan seharga sepersepuluh tanpa ada yang bisa ia lakukan.
    ///
    /// Ditulis sebagai status, bukan dengan menghapus barisnya, supaya klien yang sempat
    /// melihat tawaran itu tahu bedanya "runner menariknya kembali" dari "tawaran itu tidak
    /// pernah ada".
    /// </summary>
    Dicabut
}

public enum PaymentStatus
{
    Pending,
    Berhasil,
    Gagal,
    Kedaluwarsa,

    /// <summary>
    /// Uangnya masuk, tapi bukan sebesar yang ditagihkan.
    ///
    /// Bukan Gagal, karena gagal berarti tidak ada uang yang berpindah dan ordernya boleh
    /// ditagihkan ulang begitu saja. Di sini ada uang yang sudah diterima dan harus
    /// dipertanggungjawabkan, entah dikembalikan atau dilengkapi, dan itu keputusan orang.
    /// Menandainya Gagal berarti uang itu hilang dari pembukuan.
    ///
    /// Ditambahkan di ujung, tidak disisipkan di tengah. Nilainya tersimpan sebagai angka di
    /// basis data, jadi menyisipkan anggota baru di tengah akan mengubah arti setiap baris
    /// yang sudah ada tanpa ada yang menyentuhnya.
    /// </summary>
    JumlahTidakCocok,

    /// <summary>
    /// Uangnya sudah diterima, lalu dikembalikan lewat pembatalan admin atas order yang
    /// sudah dibayar.
    ///
    /// Bukan Gagal: transaksi yang gagal berarti uangnya tidak pernah sampai, dan boleh
    /// ditagihkan ulang begitu saja lewat transaksi baru. Di sini uangnya sungguh pernah
    /// masuk (<see cref="Payment.SettledAt"/> tetap terisi, tidak dikosongkan), lalu
    /// dikembalikan; keduanya adalah dua kejadian berbeda yang harus tetap kelihatan
    /// terpisah kalau ada yang menelusuri kenapa order ini batal padahal sudah lunas.
    ///
    /// Pengembaliannya sendiri catatan pembukuan, bukan panggilan ke gateway pembayaran:
    /// selama capstone ini berjalan di sandbox (rencana bagian 6), tidak ada uang sungguhan
    /// yang berpindah untuk dikembalikan lewat API mana pun.
    /// </summary>
    Dikembalikan
}

public static class OrderStatusExtensions
{
    /// <summary>
    /// Order yang masih berjalan. Selesai dan batal adalah keadaan akhir: tidak ada tindakan
    /// yang boleh menghidupkannya lagi, termasuk mengirim pesan ke chatnya.
    /// </summary>
    public static bool Aktif(this OrderStatus status) =>
        status is not (OrderStatus.Selesai or OrderStatus.Batal);
}

public static class ServiceTypeExtensions
{
    /// <summary>
    /// Jalur mana yang dipakai satu jenis layanan. Wajib sama persis dengan
    /// <c>ServiceType</c> di aplikasi mobile, yang menaruh pemetaan ini di enum-nya.
    /// </summary>
    public static OrderTrack Track(this ServiceType serviceType) => serviceType switch
    {
        ServiceType.AnterJemput => OrderTrack.JalurA,
        ServiceType.JastipMakanan => OrderTrack.JalurA,
        ServiceType.JastipBarang => OrderTrack.JalurA,
        ServiceType.BantuPindahKos => OrderTrack.JalurA,
        ServiceType.BersihKos => OrderTrack.JalurB,
        ServiceType.BersihKamarMandi => OrderTrack.JalurB,
        ServiceType.PermintaanLain => OrderTrack.JalurB,
        _ => throw new ArgumentOutOfRangeException(nameof(serviceType), serviceType, null),
    };

    /// <summary>
    /// Nama layanan sebagaimana orang membacanya, dipakai isi notifikasi push.
    ///
    /// Wajib sama persis dengan <c>serviceCatalog</c> di aplikasi mobile, dan dijaga sama
    /// oleh <c>NamaLayananSelarasDenganMobileTests</c>. Sisi server memang bukan tempat
    /// alami untuk teks tampilan -- seluruh nama layanan lain di aplikasi datang dari
    /// katalog di sisi mobile -- tapi notifikasi push adalah satu-satunya kalimat yang
    /// disusun server dan dibaca langsung orang, tanpa pernah melewati layar mana pun yang
    /// bisa menerjemahkannya.
    /// </summary>
    public static string NamaTampilan(this ServiceType serviceType) => serviceType switch
    {
        ServiceType.AnterJemput => "Anter Jemput",
        ServiceType.JastipMakanan => "Jastip Makanan",
        ServiceType.JastipBarang => "Jastip Barang",
        ServiceType.BantuPindahKos => "Bantu Pindah Kos",
        ServiceType.BersihKos => "Bersih-Bersih Kos",
        ServiceType.BersihKamarMandi => "Bersih Kamar Mandi",
        ServiceType.PermintaanLain => "Permintaan Lain",
        _ => throw new ArgumentOutOfRangeException(nameof(serviceType), serviceType, null),
    };
}

/// <summary>
/// Bentuk potongan organisasi dari harga satu order, sebelum sisanya dibagikan ke runner.
/// </summary>
/// <remarks>
/// Ada dua, bukan satu, karena pertanyaan penguncinya ke mitra memang ditulis dengan dua
/// kemungkinan jawaban: "bagi hasil runner vs organisasi: berapa persen atau berapa rupiah?"
/// (rencana capstone bagian 14.8). Menyediakan cuma satu bentuk berarti menebak jawabannya,
/// dan tebakan yang salah bukan sekadar angka yang perlu diganti melainkan kolom yang perlu
/// ditambah beserta migrasinya.
///
/// Keduanya tidak pernah berlaku bersamaan. Admin memilih salah satu, dan yang tidak dipakai
/// diabaikan kalkulator. Membiarkan keduanya berlaku sekaligus berarti rumusnya jadi
/// bertingkat ("sekian persen lalu dipotong sekian lagi"), bentuk yang tidak pernah disebut
/// siapa pun dan jauh lebih sulit dijelaskan ke runner yang mempertanyakan bayarannya.
/// </remarks>
public enum ModeKomisi
{
    /// <summary>Organisasi mengambil sekian persen dari harga order.</summary>
    Persen,

    /// <summary>Organisasi mengambil sekian rupiah tetap dari tiap order, berapa pun harganya.</summary>
    Tetap
}
