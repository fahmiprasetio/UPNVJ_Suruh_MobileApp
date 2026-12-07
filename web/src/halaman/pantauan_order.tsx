import { useCallback, useEffect, useRef, useState } from 'react';
import { Link } from 'react-router-dom';

import { useSesi } from '../auth/sesi';
import { daftarOrder, ringkasanBulananOrder, ringkasanStatusOrder } from '../inti/api_admin';
import { formatRupiah, formatWaktuRelatif, labelLayanan, labelStatus } from '../inti/format';
import { gunakanMuat } from '../inti/gunakan_muat';
import type {
  Order,
  RingkasanBulananOrder,
  RingkasanStatusOrder,
  StatusOrder,
} from '../inti/tipe';
import { Kosong, KotakGalat, Memuat } from '../komponen/keadaan';
import { LencanaJalur, LencanaStatus, nadaStatus } from '../komponen/lencana';

/**
 * Pantauan order: seluruh order yang ada di sistem, disaring statusnya.
 *
 * Layar pertama yang dibuka admin, dan gunanya satu: menemukan order yang macet sebelum
 * kliennya yang menemukannya lebih dulu. Karena itu urutannya terbaru di atas (ikut
 * backend), penyaring statusnya ada di depan, dan lama menunggu ditulis sebagai "12 menit
 * lalu", bukan sebagai jam dinding yang harus dihitung sendiri.
 */

const UKURAN_HALAMAN = 20;

/**
 * Penyaring yang disediakan, beserta urutannya.
 *
 * Bukan seluruh anggota StatusOrder. `MenungguPersetujuanKlien` tidak pernah lagi
 * diproduksi backend sejak Jalur B jadi tawar-menawar, jadi tombolnya cuma akan
 * menghasilkan daftar kosong selamanya; order lama yang masih menyandangnya tetap
 * terlihat lewat penyaring "Semua".
 */
const penyaringStatus: { nilai: StatusOrder | undefined; label: string }[] = [
  { nilai: undefined, label: 'Semua' },
  { nilai: 'Permintaan', label: 'Menunggu Tawaran' },
  { nilai: 'MenungguPembayaran', label: 'Menunggu Pembayaran' },
  { nilai: 'MencariRunner', label: 'Mencari Runner' },
  { nilai: 'Dikerjakan', label: 'Dikerjakan' },
  { nilai: 'Selesai', label: 'Selesai' },
  { nilai: 'Batal', label: 'Batal' },
];

export function HalamanPantauanOrder() {
  const { api, hub } = useSesi();
  const [status, setStatus] = useState<StatusOrder | undefined>(undefined);
  // Berdiri terpisah dari `status`, bukan salah satu nilainya, karena menunggu keputusan
  // pembatalan bukan status order: ordernya tetap MencariRunner atau Dikerjakan sementara
  // permintaannya menunggu. Keduanya boleh menyala bersamaan dan menyempit bersama.
  const [mintaBatal, setMintaBatal] = useState(false);
  const [macet, setMacet] = useState(false);
  const [halaman, setHalaman] = useState(1);

  const ambil = useCallback(
    (sinyal: AbortSignal) =>
      daftarOrder(api, { status, mintaBatal, macet, halaman, ukuran: UKURAN_HALAMAN }, sinyal),
    [api, status, mintaBatal, macet, halaman],
  );

  const { data, memuat, galat, muatUlang } = gunakanMuat(ambil, { segarkanBerkala: true });

  // Diagram memakai ringkasan sendiri, bukan baris yang sedang tampil: tabel di bawah
  // dipotong per halaman dan bisa sedang disaring, sedangkan diagram menjawab pertanyaan
  // lain — dari seluruh order yang ada, berapa yang selesai, berapa yang batal.
  const ambilRingkasan = useCallback(
    (sinyal: AbortSignal) => ringkasanStatusOrder(api, sinyal),
    [api],
  );
  const {
    data: ringkasan,
    galat: galatRingkasan,
    muatUlang: muatUlangRingkasan,
  } = gunakanMuat(ambilRingkasan, { segarkanBerkala: true });

  // Tren bulanan punya endpoint sendiri karena pengelompokannya menurut bulan, bukan
  // menurut status. Tetap dari seluruh order, dan tetap tidak mengikuti penyaring.
  const ambilBulanan = useCallback(
    (sinyal: AbortSignal) => ringkasanBulananOrder(api, sinyal),
    [api],
  );
  const {
    data: bulanan,
    galat: galatBulanan,
    muatUlang: muatUlangBulanan,
  } = gunakanMuat(ambilBulanan, { segarkanBerkala: true });

  // Jaring penyegar tambahan, bukan pengganti `segarkanBerkala` di atas. Begitu ada order
  // yang berubah, dashboard ini biasanya tahu dalam hitungan detik, bukan menunggu sampai
  // lima belas detik habis; kalau sambungan hub-nya putus untuk suatu sebab (jaringan
  // kampus yang goyah, tab yang lama tidak difokuskan), pengambilan berkala tadi tetap
  // menjaga layar ini tidak basi selamanya.
  useEffect(
    () =>
      hub.onPerubahan(() => {
        muatUlang();
        muatUlangRingkasan();
        muatUlangBulanan();
      }),
    [hub, muatUlang, muatUlangRingkasan, muatUlangBulanan],
  );

  const labelPenyaringAktif = penyaringStatus.find((p) => p.nilai === status)?.label;

  return (
    <section className="pantauan">
      <header className="pantauan__kepala">
        <h1>Pantauan Order</h1>
        {data && (
          <p className="pantauan__hitungan">
            {data.total} order{status ? ' berstatus ' + labelPenyaringAktif : ''}
            {mintaBatal ? ' yang meminta dibatalkan' : ''}
            {macet ? ' yang macet' : ''}
          </p>
        )}
      </header>

      {galatRingkasan !== null && (
        <KotakGalat galat={galatRingkasan} cobaLagi={muatUlangRingkasan} />
      )}
      {galatBulanan !== null && (
        <KotakGalat galat={galatBulanan} cobaLagi={muatUlangBulanan} />
      )}
      <div className="grafik-pasangan">
        {ringkasan !== null && <DiagramStatusOrder ringkasan={ringkasan} />}
        {bulanan !== null && <DiagramBulanan bulanan={bulanan} />}
      </div>

      <div className="pantauan__penyaring" role="group" aria-label="Saring menurut status">
        {penyaringStatus.map((penyaring) => (
          <button
            key={penyaring.label}
            type="button"
            className={penyaring.nilai === status ? 'cip cip--aktif' : 'cip'}
            aria-pressed={penyaring.nilai === status}
            onClick={() => {
              setStatus(penyaring.nilai);
              // Halaman dikembalikan ke satu setiap penyaring berganti. Tanpa ini, admin
              // yang sedang di halaman 3 lalu menyaring ke status yang cuma punya satu
              // halaman akan melihat daftar kosong dan menyangka ordernya tidak ada.
              setHalaman(1);
            }}
          >
            {penyaring.label}
          </button>
        ))}
      </div>

      {/* Berdiri sendiri, terpisah dari deretan status di atasnya, karena isinya
          berbeda jenis: penyaring status memilah order menurut keadaannya, sedangkan yang
          ini satu-satunya antrean di dashboard yang menuntut jawaban. Di ujungnya ada uang
          yang dikembalikan atau tidak, dan klien yang sedang menunggu jawabannya. */}
      <div className="pantauan__penyaring">
        <button
          type="button"
          className={mintaBatal ? 'cip cip--aktif' : 'cip'}
          aria-pressed={mintaBatal}
          onClick={() => {
            setMintaBatal((sebelumnya) => !sebelumnya);
            setHalaman(1);
          }}
        >
          Minta dibatalkan
        </button>
        {/* Disaring server, bukan di sini. Menyaring baris yang sudah terlanjur terpotong
            per halaman berarti order macet yang kebetulan berada di halaman kedua tidak
            pernah ditemukan siapa pun — dan itu justru yang paling lama menunggu. */}
        <button
          type="button"
          className={macet ? 'cip cip--aktif' : 'cip'}
          aria-pressed={macet}
          onClick={() => {
            setMacet((sebelumnya) => !sebelumnya);
            setHalaman(1);
          }}
        >
          Macet
        </button>
      </div>

      {galat !== null && <KotakGalat galat={galat} cobaLagi={muatUlang} />}
      {memuat && data === null && <Memuat />}
      {data !== null && data.isi.length === 0 && (
        <Kosong
          keterangan={
            mintaBatal
              ? 'Tidak ada permintaan pembatalan yang menunggu jawaban.'
              : 'Tidak ada order yang cocok dengan penyaring ini.'
          }
        />
      )}

      {data !== null && data.isi.length > 0 && (
        <>
          <table className="tabel">
            <thead>
              <tr>
                <th scope="col">Kode</th>
                <th scope="col">Layanan</th>
                <th scope="col">Klien</th>
                <th scope="col">Status</th>
                <th scope="col">Harga</th>
                <th scope="col">Masuk</th>
                <th scope="col">Chat</th>
              </tr>
            </thead>
            <tbody>
              {data.isi.map((order) => (
                <BarisOrder key={order.id} order={order} />
              ))}
            </tbody>
          </table>

          <nav className="halaman-nav" aria-label="Halaman">
            <button
              type="button"
              className="tombol tombol--halus"
              disabled={halaman <= 1}
              onClick={() => setHalaman((n) => n - 1)}
            >
              Sebelumnya
            </button>
            <span>
              Halaman {data.halaman} dari {Math.max(data.totalHalaman, 1)}
            </span>
            <button
              type="button"
              className="tombol tombol--halus"
              disabled={halaman >= data.totalHalaman}
              onClick={() => setHalaman((n) => n + 1)}
            >
              Berikutnya
            </button>
          </nav>
        </>
      )}
    </section>
  );
}

/**
 * Sebaran order menurut status, sebagai diagram lingkaran.
 *
 * Sengaja bukan pustaka grafik: yang dibutuhkan cuma satu deret angka dari server, dan satu
 * potongan per status. Menambahkan dependensi grafik untuk ini berarti membawa ratusan
 * kilobyte dan satu cara baru menggambar grafik yang harus dipelajari orang berikutnya.
 *
 * Persentase dan jumlahnya baru muncul saat potongannya disentuh. Itu bukan penyembunyian
 * informasi: legenda di sebelahnya tetap menyebut semua status yang ada, dan angka yang
 * menempel di setiap potongan justru tidak terbaca pada potongan yang tipis.
 *
 * Warnanya mengikuti nada yang sama dengan lencana status, bukan warna bebas pilihan sendiri.
 */
function DiagramStatusOrder({ ringkasan }: { ringkasan: RingkasanStatusOrder[] }) {
  const { panggung, petunjuk, tampilkan, sembunyikan } = usePetunjuk();

  const total = ringkasan.reduce((jumlah, b) => jumlah + b.jumlah, 0);
  const irisan = irisanLingkaran(ringkasan, total);
  const tunggal = irisan.length === 1 ? (irisan[0] ?? null) : null;

  return (
    <figure
      className="grafik"
      ref={panggung}
      aria-labelledby="judul-grafik-status"
      onMouseLeave={sembunyikan}
    >
      <figcaption className="grafik__judul" id="judul-grafik-status">
        Sebaran Status Order
      </figcaption>
      <p className="grafik__catatan">
        {total} order, dihitung dari seluruh order, tidak mengikuti penyaring di bawah.
      </p>

      {total === 0 ? (
        <p className="grafik__kosong">Belum ada order untuk digambarkan.</p>
      ) : (
        <div className="grafik-pie">
          <svg
            className="grafik-pie__gambar"
            viewBox={`0 0 ${UKURAN_LINGKARAN} ${UKURAN_LINGKARAN}`}
            role="img"
            aria-label={
              `Sebaran ${total} order menurut status. ` +
              ringkasan
                .map(
                  (b) =>
                    `${labelStatus(b.status)} ${persenDari(b.jumlah, total)} (${b.jumlah} order)`,
                )
                .join(', ') +
              '.'
            }
          >
            {tunggal !== null ? (
              <circle
                cx={PUSAT_LINGKARAN}
                cy={PUSAT_LINGKARAN}
                r={JARI_JARI_LINGKARAN}
                className={'grafik-pie__irisan grafik-pie__irisan--' + nadaStatus(tunggal.status)}
                onMouseMove={(e) =>
                  tampilkan(e, labelStatus(tunggal.status), [
                    `${persenDari(tunggal.jumlah, total)} (${tunggal.jumlah} order)`,
                  ])
                }
                onMouseLeave={sembunyikan}
              />
            ) : (
              irisan.map((potongan) => (
                <path
                  key={potongan.status}
                  d={jalurIrisan(potongan)}
                  className={
                    'grafik-pie__irisan grafik-pie__irisan--' + nadaStatus(potongan.status)
                  }
                  onMouseMove={(e) =>
                    tampilkan(e, labelStatus(potongan.status), [
                      `${persenDari(potongan.jumlah, total)} (${potongan.jumlah} order)`,
                    ])
                  }
                  onMouseLeave={sembunyikan}
                />
              ))
            )}
          </svg>

          <ul className="grafik-pie__legenda">
            {ringkasan.map(({ status }) => (
              <li key={status}>
                <span
                  className={'grafik-pie__contoh grafik-pie__contoh--' + nadaStatus(status)}
                  aria-hidden="true"
                />
                {labelStatus(status)}
              </li>
            ))}
          </ul>
        </div>
      )}

      {petunjuk !== null && <KotakPetunjuk petunjuk={petunjuk} />}
    </figure>
  );
}

/**
 * Jumlah order yang masuk setiap bulan, sebagai diagram garis.
 *
 * Sumbu-x selalu berisi bulan yang sama panjangnya dengan yang diminta server, termasuk
 * bulan yang tidak punya order. Tanpa bulan kosong, garisnya melompat dari satu bulan yang
 * ada ordernya ke bulan lain, dan justru bulan-bulan sepi itulah yang ingin dilihat admin.
 *
 * Titiknya bisa disentuh untuk melihat rincian status pada bulan itu. Titik kosong tetap
 * digambar dan tetap bisa disentuh: "Februari: 0 order" adalah jawaban, bukan ketiadaan.
 */
function DiagramBulanan({ bulanan }: { bulanan: RingkasanBulananOrder[] }) {
  const { panggung, petunjuk, tampilkan, sembunyikan } = usePetunjuk();

  const maks = Math.max(...bulanan.map((b) => b.total), 1);
  // Angka kecil (0-4) diberi satu garis per nilai supaya sumbunya terbaca sebagai bilangan
  // bulat; angka besar dibulatkan ke langkah yang menghasilkan paling banyak lima garis.
  const langkah = maks <= 4 ? 1 : Math.ceil(maks / 4);
  const puncak = Math.ceil(maks / langkah) * langkah;
  const kisi = Array.from({ length: puncak / langkah + 1 }, (_, i) => i * langkah);

  const lebarPlot = LEBAR_GRAFIK - TEPI.kiri - TEPI.kanan;
  const tinggiPlot = TINGGI_GRAFIK - TEPI.atas - TEPI.bawah;
  const posisiX = (i: number) =>
    bulanan.length <= 1
      ? TEPI.kiri + lebarPlot / 2
      : TEPI.kiri + (i / (bulanan.length - 1)) * lebarPlot;
  const posisiY = (jumlah: number) => TEPI.atas + tinggiPlot - (jumlah / puncak) * tinggiPlot;

  const titik = bulanan.map((b, i) => ({
    ...b,
    x: posisiX(i),
    y: posisiY(b.total),
  }));
  const dasar = posisiY(0);
  const awal = titik[0];
  const akhir = titik[titik.length - 1];
  const area =
    awal !== undefined && akhir !== undefined
      ? `M ${awal.x} ${dasar} L ${titik.map((t) => `${t.x} ${t.y}`).join(' L ')} ` +
        `L ${akhir.x} ${dasar} Z`
      : '';

  return (
    <figure
      className="grafik"
      ref={panggung}
      aria-labelledby="judul-grafik-bulanan"
      onMouseLeave={sembunyikan}
    >
      <figcaption className="grafik__judul" id="judul-grafik-bulanan">
        Order per Bulan
      </figcaption>
      <p className="grafik__catatan">
        {bulanan.length} bulan terakhir, termasuk bulan tanpa order. Arahkan kursor ke titik
        untuk rincian statusnya.
      </p>

      <svg
        className="grafik-garis"
        viewBox={`0 0 ${LEBAR_GRAFIK} ${TINGGI_GRAFIK}`}
        role="img"
        aria-label={
          'Jumlah order yang masuk setiap bulan. ' +
          bulanan
            .map((b) => `${labelBulanPanjang(b.bulan)}: ${b.total} order`)
            .join(', ') +
          '.'
        }
      >
        {kisi.map((nilai) => (
          <g key={nilai}>
            <line
              x1={TEPI.kiri}
              x2={LEBAR_GRAFIK - TEPI.kanan}
              y1={posisiY(nilai)}
              y2={posisiY(nilai)}
              className="grafik-garis__kisi"
            />
            <text
              x={TEPI.kiri - 7}
              y={posisiY(nilai)}
              textAnchor="end"
              dominantBaseline="middle"
              className="grafik-garis__sumbu"
            >
              {nilai}
            </text>
          </g>
        ))}

        <path d={area} className="grafik-garis__area" />
        <polyline points={titik.map((t) => `${t.x},${t.y}`).join(' ')} className="grafik-garis__garis" />

        {titik.map((t) => (
          <g key={t.bulan}>
            {/* Sasaran sentuh yang lebih besar dari titiknya. Titik setinggi beberapa piksel
                terlalu sulit dikenai kursor, apalagi di layar sentuh. */}
            <circle
              cx={t.x}
              cy={t.y}
              r={11}
              className="grafik-garis__sasaran"
              onMouseMove={(e) =>
                tampilkan(
                  e,
                  `${labelBulanPanjang(t.bulan)} — ${t.total} order`,
                  rincianStatus(t),
                )
              }
              onMouseLeave={sembunyikan}
            />
            <circle cx={t.x} cy={t.y} r={4} className="grafik-garis__titik" />
            <text
              x={t.x}
              y={TINGGI_GRAFIK - 8}
              textAnchor="middle"
              className="grafik-garis__sumbu"
            >
              {labelBulanPendek(t.bulan)}
            </text>
          </g>
        ))}
      </svg>

      {petunjuk !== null && <KotakPetunjuk petunjuk={petunjuk} />}
    </figure>
  );
}

// --- Alat gambar diagram (tanpa pustaka) ---

const UKURAN_LINGKARAN = 180;
const PUSAT_LINGKARAN = UKURAN_LINGKARAN / 2;
const JARI_JARI_LINGKARAN = PUSAT_LINGKARAN - 8;

const LEBAR_GRAFIK = 360;
const TINGGI_GRAFIK = 200;
const TEPI = { atas: 14, kanan: 14, bawah: 26, kiri: 30 };

interface PotonganLingkaran {
  status: StatusOrder;
  jumlah: number;
  mulai: number;
  bagian: number;
}

function irisanLingkaran(
  ringkasan: RingkasanStatusOrder[],
  total: number,
): PotonganLingkaran[] {
  // Mulai dari puncak lingkaran (-90 derajat), bukan dari arah jam tiga, supaya potongan
  // pertama terbaca sebagai "yang paling atas" seperti diagram lingkaran pada umumnya.
  let sudut = -Math.PI / 2;

  return ringkasan.map(({ status, jumlah }) => {
    const bagian = (jumlah / total) * Math.PI * 2;
    const potongan = { status, jumlah, mulai: sudut, bagian };
    sudut += bagian;
    return potongan;
  });
}

function jalurIrisan({ mulai, bagian }: PotonganLingkaran): string {
  const akhir = mulai + bagian;
  const x1 = PUSAT_LINGKARAN + JARI_JARI_LINGKARAN * Math.cos(mulai);
  const y1 = PUSAT_LINGKARAN + JARI_JARI_LINGKARAN * Math.sin(mulai);
  const x2 = PUSAT_LINGKARAN + JARI_JARI_LINGKARAN * Math.cos(akhir);
  const y2 = PUSAT_LINGKARAN + JARI_JARI_LINGKARAN * Math.sin(akhir);
  const busurBesar = bagian > Math.PI ? 1 : 0;

  return (
    `M ${PUSAT_LINGKARAN} ${PUSAT_LINGKARAN} ` +
    `L ${x1} ${y1} ` +
    `A ${JARI_JARI_LINGKARAN} ${JARI_JARI_LINGKARAN} 0 ${busurBesar} 1 ${x2} ${y2} Z`
  );
}

const formatPersen = new Intl.NumberFormat('id-ID', { maximumFractionDigits: 1 });

function persenDari(jumlah: number, total: number): string {
  return formatPersen.format(total === 0 ? 0 : (jumlah / total) * 100) + '%';
}

const formatBulanPendek = new Intl.DateTimeFormat('id-ID', { month: 'short' });
const formatBulanPanjang = new Intl.DateTimeFormat('id-ID', { month: 'long', year: 'numeric' });

function tanggalBulan(bulan: string): Date {
  const [tahun, nomor] = bulan.split('-');
  return new Date(Number(tahun ?? 0), Number(nomor ?? 1) - 1, 1);
}

function labelBulanPendek(bulan: string): string {
  return formatBulanPendek.format(tanggalBulan(bulan));
}

function labelBulanPanjang(bulan: string): string {
  return formatBulanPanjang.format(tanggalBulan(bulan));
}

function rincianStatus(bulan: RingkasanBulananOrder): string[] {
  if (bulan.perStatus.length === 0) return ['Belum ada order'];

  return bulan.perStatus.map((s) => `${labelStatus(s.status)} = ${s.jumlah}`);
}

interface Petunjuk {
  x: number;
  y: number;
  /** Tooltip dibalik ke kiri kursor kalau kursor sudah di separuh kanan kartu. */
  terbalik: boolean;
  judul: string;
  baris: string[];
}

type PenampilPetunjuk = (
  e: { clientX: number; clientY: number },
  judul: string,
  baris: string[],
) => void;

/**
 * Posisi kotak petunjuk mengikuti kursor, dihitung terhadap kartunya sendiri.
 *
 * Dibuat satu tempat karena dua diagram memakainya dengan aturan yang sama: muncul di dekat
 * yang disentuh, dan tidak keluar dari tepi kanan kartu.
 */
function usePetunjuk() {
  const panggung = useRef<HTMLElement | null>(null);
  const [petunjuk, setPetunjuk] = useState<Petunjuk | null>(null);

  const tampilkan: PenampilPetunjuk = (e, judul, baris) => {
    const kotak = panggung.current?.getBoundingClientRect();
    if (!kotak) return;

    const x = e.clientX - kotak.left;
    setPetunjuk({
      x,
      y: e.clientY - kotak.top,
      terbalik: x > kotak.width / 2,
      judul,
      baris,
    });
  };

  return {
    panggung,
    petunjuk,
    tampilkan,
    sembunyikan: () => setPetunjuk(null),
  };
}

function KotakPetunjuk({ petunjuk }: { petunjuk: Petunjuk }) {
  return (
    <div
      className={petunjuk.terbalik ? 'grafik__petunjuk grafik__petunjuk--kiri' : 'grafik__petunjuk'}
      style={{ left: petunjuk.x, top: petunjuk.y }}
      aria-hidden="true"
    >
      <strong>{petunjuk.judul}</strong>
      {petunjuk.baris.map((baris) => (
        <span key={baris}>{baris}</span>
      ))}
    </div>
  );
}

function BarisOrder({ order }: { order: Order }) {
  return (
    <tr className={order.macet ? 'tabel__baris--macet' : undefined}>
      <td>
        <Link to={'/order/' + order.id} className="tautan-kode">
          {order.kodeOrder}
        </Link>{' '}
        <LencanaJalur jalur={order.track} />
      </td>
      <td>{labelLayanan(order.serviceType)}</td>
      <td>{order.namaKlien}</td>
      <td>
        <LencanaStatus status={order.status} />
        {order.mintaBatalPada !== null && (
          // Ditandai di kolom status, bukan kolom tersendiri, karena inilah yang paling
          // menentukan apa yang harus dilakukan admin terhadap baris ini — lebih menentukan
          // daripada statusnya sendiri.
          <span className="tanda-macet" title={'Diminta ' + formatWaktuRelatif(order.mintaBatalPada)}>
            minta batal
          </span>
        )}
        {order.macet && (
          <span className="tanda-macet" title="Sudah terlalu lama menganggur tanpa runner.">
            macet
          </span>
        )}
      </td>
      <td className="tabel__angka">
        {/* Harga usulan klien ditulis miring supaya tidak terbaca sebagai harga yang sudah
            disepakati. Selama Jalur B masih menunggu tawaran, yang ada baru titik awal
            tawar-menawar, bukan harga. */}
        {order.harga !== null ? (
          formatRupiah(order.harga)
        ) : order.hargaUsulan !== null ? (
          <em title="Harga usulan klien, belum disepakati">{formatRupiah(order.hargaUsulan)}</em>
        ) : (
          '-'
        )}
      </td>
      <td title={order.dibuatPada}>{formatWaktuRelatif(order.dibuatPada)}</td>
      <td className="tabel__angka">{order.jumlahPesan > 0 ? order.jumlahPesan : '-'}</td>
    </tr>
  );
}
