import { act, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { describe, expect, it, vi } from 'vitest';

import { PenyediaSesi } from '../src/auth/sesi';
import { HalamanPantauanOrder } from '../src/halaman/pantauan_order';
import { KlienApi } from '../src/inti/klien_api';
import type {
  Halaman,
  Order,
  RingkasanBulananOrder,
  RingkasanStatusOrder,
} from '../src/inti/tipe';
import { buatKendaliHub, buatTiruanHub } from './dukungan_hub';

function order(ubah: Partial<Order> = {}): Order {
  return {
    id: '22222222-2222-2222-2222-222222222222',
    kodeOrder: 'SRH-001',
    serviceType: 'AnterJemput',
    track: 'JalurA',
    status: 'MencariRunner',
    klienId: '33333333-3333-3333-3333-333333333333',
    namaKlien: 'Sinta',
    harga: 30000,
    hargaUsulan: null,
    deskripsi: null,
    alamatJemput: null,
    alamatTujuan: null,
    jarakKm: null,
    jumlahRunnerDibutuhkan: 1,
    jenisKendaraan: null,
    fotoEstimasiUrl: null,
    runners: [],
    estimasiDurasiMenit: null,
    jadwalMulai: null,
    fotoBuktiUrl: null,
    catatanSerahTerima: null,
    penawaran: [],
    jumlahPesan: 0,
    dibuatPada: new Date().toISOString(),
    dibayarPada: null,
    selesaiPada: null,
    mintaBatalPada: null,
    macet: false,
    ...ubah,
  };
}

/*
 * Aturan "macet" tidak lagi diuji di sini karena tidak lagi tinggal di sini.
 *
 * Dulu dashboard punya ambangnya sendiri dan menghitung sendiri dari waktu pembuatan order,
 * jadi seluruh aturannya ada di berkas ini dan diuji di berkas ini. Sekarang server yang
 * memutuskan dan mengirimkan hasilnya sebagai satu bendera (`OrderMacet` di backend, diuji
 * di `OrderMacetTests`), termasuk koreksi yang ikut ketahuan saat memindahkannya: untuk
 * order yang sedang mencari runner, hitungannya mulai dari kapan ia dibayar, bukan kapan ia
 * dibuat.
 *
 * Yang tersisa diuji di sini justru yang memang milik layar ini: benderanya dipakai apa
 * adanya, dan penyaringnya sungguh sampai ke server.
 */

function jawabanJson(isi: unknown) {
  return new Response(JSON.stringify(isi), {
    status: 200,
    headers: { 'Content-Type': 'application/json' },
  });
}

function pasang(
  isi: Order[],
  total = isi.length,
  buatHub = buatTiruanHub,
  ringkasan: RingkasanStatusOrder[] = [],
  bulanan: RingkasanBulananOrder[] = [],
) {
  const halaman: Halaman<Order> = {
    isi,
    total,
    halaman: 1,
    ukuranHalaman: 20,
    totalHalaman: Math.max(Math.ceil(total / 20), 1),
  };

  // Satu tiruan fetch, tiga endpoint. Kedua diagram dan tabel dimuat bersamaan; tanpa
  // membedakan alamatnya, semuanya akan menerima bentuk jawaban yang sama dan tes ini
  // menguji tiruan yang salah.
  const ambil = vi.fn((url: string) => {
    const alamat = String(url);
    if (alamat.includes('/ringkasan-status')) return Promise.resolve(jawabanJson(ringkasan));
    if (alamat.includes('/ringkasan-bulanan')) return Promise.resolve(jawabanJson(bulanan));
    return Promise.resolve(jawabanJson(halaman));
  });

  const buatKlien = (bacaToken: () => string | null) =>
    new KlienApi(bacaToken, 'http://uji', ambil as unknown as typeof fetch);

  render(
    <MemoryRouter>
      <PenyediaSesi buatKlien={buatKlien} buatHub={buatHub}>
        <HalamanPantauanOrder />
      </PenyediaSesi>
    </MemoryRouter>,
  );

  return ambil;
}

/** Panggilan ke daftar order, bukan ke ringkasan yang dipakai diagram. */
function panggilanDaftar(ambil: ReturnType<typeof vi.fn>) {
  return ambil.mock.calls.filter(
    ([url]) =>
      String(url).includes('/api/admin/orders') && !String(url).includes('/ringkasan-'),
  );
}

function panggilanRingkasan(ambil: ReturnType<typeof vi.fn>) {
  return ambil.mock.calls.filter(([url]) => String(url).includes('/ringkasan-status'));
}

function panggilanBulanan(ambil: ReturnType<typeof vi.fn>) {
  return ambil.mock.calls.filter(([url]) => String(url).includes('/ringkasan-bulanan'));
}

describe('HalamanPantauanOrder', () => {
  it('membedakan daftar kosong dari daftar yang gagal dimuat', async () => {
    // Tabel tanpa baris tidak bisa dibedakan dari daftar yang gagal, dan admin akan
    // menunggu sesuatu yang tidak akan pernah muncul.
    pasang([]);
    expect(
      await screen.findByText('Tidak ada order yang cocok dengan penyaring ini.'),
    ).toBeInTheDocument();
  });

  it('menampilkan harga usulan klien sebagai angka yang belum disepakati', async () => {
    pasang([
      order({
        track: 'JalurB',
        status: 'Permintaan',
        serviceType: 'BersihKos',
        harga: null,
        hargaUsulan: 50000,
      }),
    ]);

    const angka = await screen.findByTitle('Harga usulan klien, belum disepakati');
    expect(angka.tagName).toBe('EM');
    expect(angka).toHaveTextContent('50.000');
  });

  it('menyebut total dari server, bukan cuma yang muat di halaman ini', async () => {
    // "Menunggu penawaran: 20" yang ternyata cuma isi satu halaman adalah kabar yang
    // menyesatkan justru ketika antreannya sedang menumpuk.
    pasang([order()], 137);
    expect(await screen.findByText('137 order')).toBeInTheDocument();
  });

  it('menandai baris yang oleh server disebut macet', async () => {
    // Benderanya dipakai apa adanya, tidak dihitung ulang di sini. Layar yang menghitung
    // sendiri akan menandai baris yang berbeda dari yang disaring server, dan bedanya baru
    // ketahuan kalau ada yang membandingkan keduanya satu per satu.
    pasang([order({ macet: true })]);

    const baris = (await screen.findByText('SRH-001')).closest('tr');
    expect(baris).not.toBeNull();
    expect(within(baris as HTMLElement).getByText('macet')).toBeInTheDocument();
  });

  it('tidak menandai baris yang tidak disebut macet, sekalipun sudah lama dibuat', async () => {
    pasang([order({ macet: false, dibuatPada: new Date(Date.now() - 86_400_000).toISOString() })]);

    const baris = (await screen.findByText('SRH-001')).closest('tr');
    expect(within(baris as HTMLElement).queryByText('macet')).not.toBeInTheDocument();
  });

  it('penyaring macet ikut terkirim ke server', async () => {
    const ambil = pasang([order()]);
    await screen.findByText('SRH-001');

    fireEvent.click(screen.getByRole('button', { name: 'Macet' }));

    await waitFor(() => {
      expect(String(panggilanDaftar(ambil).at(-1)![0])).toContain('macet=true');
    });
  });

  it('memuat ulang begitu hub mengabarkan ada order yang berubah', async () => {
    // Jaring penyegar tambahan di atas pengambilan berkala 15 detik: begitu ada kabar
    // dari hub, layar ini harus menanyakan ulang daftarnya tanpa menunggu jeda itu habis.
    const { hub, picu } = buatKendaliHub();
    const ambil = pasang([order()], 1, () => hub);

    await screen.findByText('SRH-001');
    expect(panggilanDaftar(ambil)).toHaveLength(1);

    act(() => picu());

    await waitFor(() => expect(panggilanDaftar(ambil)).toHaveLength(2));
  });

  /**
   * Satu-satunya antrean di dashboard yang isinya menuntut jawaban, bukan sekadar ditonton.
   * Tanpa penanda dan penyaringnya, admin harus memindai seluruh daftar order untuk
   * menemukan yang mana yang sedang bertanya.
   */
  it('menandai baris order yang sedang meminta dibatalkan', async () => {
    pasang([order({ mintaBatalPada: new Date(Date.now() - 180_000).toISOString() })]);

    const baris = (await screen.findByText('SRH-001')).closest('tr');
    expect(baris).not.toBeNull();
    expect(within(baris as HTMLElement).getByText('minta batal')).toBeInTheDocument();
  });

  it('baris biasa tidak ikut ditandai', async () => {
    pasang([order()]);

    const baris = (await screen.findByText('SRH-001')).closest('tr');
    expect(within(baris as HTMLElement).queryByText('minta batal')).not.toBeInTheDocument();
  });

  it('penyaring antrean pembatalan ikut terkirim ke server', async () => {
    const ambil = pasang([order()]);
    await screen.findByText('SRH-001');

    fireEvent.click(screen.getByRole('button', { name: 'Minta dibatalkan' }));

    await waitFor(() => {
      const terakhir = String(panggilanDaftar(ambil).at(-1)![0]);
      expect(terakhir).toContain('mintaBatal=true');
    });
  });

  /// Penyaring yang mati tidak boleh terkirim sebagai "false" yang harus ditafsirkan server.
  it('penyaring yang mati tidak ikut terkirim sama sekali', async () => {
    const ambil = pasang([order()]);
    await screen.findByText('SRH-001');

    expect(String(panggilanDaftar(ambil).at(-1)![0])).not.toContain('mintaBatal');
  });

  /**
   * Diagram adalah satu-satunya tempat admin bisa melihat "berapa yang selesai dan berapa
   * yang batal" sekaligus. Tabel di bawahnya cuma memuat satu halaman dan bisa tersaring,
   * jadi angkanya harus datang dari ringkasan server, bukan dihitung dari baris yang tampil.
   */
  it('menampilkan sebaran order menurut status sebagai diagram lingkaran', async () => {
    pasang([order()], 1, buatTiruanHub, [
      { status: 'Selesai', jumlah: 3 },
      { status: 'Batal', jumlah: 1 },
    ]);

    const grafik = (await screen.findByText('Sebaran Status Order')).closest('figure');
    expect(grafik).not.toBeNull();

    expect(
      within(grafik as HTMLElement).getByText(
        '4 order, dihitung dari seluruh order, tidak mengikuti penyaring di bawah.',
      ),
    ).toBeInTheDocument();

    // Legenda menyebut setiap status yang ada, sekalipun potongannya terlalu tipis untuk
    // diberi tulisan sendiri.
    expect(within(grafik as HTMLElement).getByText('Selesai')).toBeInTheDocument();
    expect(within(grafik as HTMLElement).getByText('Batal')).toBeInTheDocument();

    // Persentase dan jumlahnya baru muncul saat potongannya disentuh.
    const irisan = (grafik as HTMLElement).querySelectorAll('.grafik-pie__irisan');
    expect(irisan).toHaveLength(2);

    fireEvent.mouseMove(irisan[0] as Element, { clientX: 40, clientY: 40 });

    expect(within(grafik as HTMLElement).getByText('75% (3 order)')).toBeInTheDocument();
  });

  it('menampilkan tren order per bulan dan rincian status pada titik yang disentuh', async () => {
    const bulanan: RingkasanBulananOrder[] = [
      { bulan: '2026-10', total: 0, perStatus: [] },
      {
        bulan: '2026-11',
        total: 4,
        perStatus: [
          { status: 'Selesai', jumlah: 3 },
          { status: 'Batal', jumlah: 1 },
        ],
      },
      { bulan: '2026-12', total: 1, perStatus: [{ status: 'Dikerjakan', jumlah: 1 }] },
    ];
    pasang([order()], 1, buatTiruanHub, [], bulanan);

    const grafik = (await screen.findByText('Order per Bulan')).closest('figure');
    expect(grafik).not.toBeNull();

    expect(
      within(grafik as HTMLElement).getByText(
        '3 bulan terakhir, termasuk bulan tanpa order. Arahkan kursor ke titik untuk rincian statusnya.',
      ),
    ).toBeInTheDocument();

    // Bulan tanpa order tetap punya titik dan labelnya sendiri.
    for (const label of ['Okt', 'Nov', 'Des']) {
      expect(within(grafik as HTMLElement).getByText(label)).toBeInTheDocument();
    }

    const titik = within(grafik as HTMLElement)
      .getByText('Nov')
      .closest('g')
      ?.querySelector('.grafik-garis__sasaran');
    expect(titik).not.toBeNull();

    fireEvent.mouseMove(titik as Element, { clientX: 60, clientY: 60 });

    expect(
      within(grafik as HTMLElement).getByText('November 2026 — 4 order'),
    ).toBeInTheDocument();
    expect(within(grafik as HTMLElement).getByText('Selesai = 3')).toBeInTheDocument();
    expect(within(grafik as HTMLElement).getByText('Batal = 1')).toBeInTheDocument();
  });

  it('grafik ikut disegarkan begitu hub mengabarkan perubahan', async () => {
    const { hub, picu } = buatKendaliHub();
    const ambil = pasang(
      [order()],
      1,
      () => hub,
      [{ status: 'Selesai', jumlah: 1 }],
      [{ bulan: '2026-12', total: 1, perStatus: [{ status: 'Selesai', jumlah: 1 }] }],
    );
    await screen.findByText('Sebaran Status Order');
    await screen.findByText('Order per Bulan');

    const ringkasanSebelum = panggilanRingkasan(ambil).length;
    const bulananSebelum = panggilanBulanan(ambil).length;
    act(() => picu());

    await waitFor(() => {
      expect(panggilanRingkasan(ambil)).toHaveLength(ringkasanSebelum + 1);
      expect(panggilanBulanan(ambil)).toHaveLength(bulananSebelum + 1);
    });
  });
});
