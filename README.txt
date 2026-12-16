GP Split VPN (Portable — x64 & ARM64)
=====================================

Aplikasi GUI Windows portabel (AnyCPU) untuk GlobalProtect VPN dalam mode
Split-Tunnel berbasis IP Whitelist. Sudah menyertakan engine gpclient
(OpenConnect + Wintun) untuk Windows x64 dan ARM64 — tidak perlu install
GP Connect maupun driver tambahan.

Hanya IP / CIDR yang dimasukkan di tabel IP Whitelist yang dilewatkan VPN.
Semua trafik lainnya langsung melewati koneksi internet normal (direct).

ISI PAKET PORTABLE
------------------
  GP-Split-VPN\
  ├── GP-Split-VPN.exe   (Aplikasi utama, single-instance + system tray)
  ├── README.txt         (Panduan singkat ini)
  └── bin\
      ├── x64\           (Engine gpclient + gpauth + Wintun untuk PC/Laptop Intel/AMD)
      ├── arm64\         (Engine gpclient + gpauth + Wintun untuk Windows ARM64)
      └── licenses\      (Lisensi open-source GP Connect / OpenConnect / Wintun)

PENTING: Ekstrak seluruh isi ZIP ke satu folder (jangan hanya mengambil .exe
tanpa folder bin\). Aplikasi otomatis memilih bin\x64\ atau bin\arm64\.

CARA PAKAI
----------
1. Ekstrak GP-Split-VPN-Portable.zip ke folder mana saja (mis. D:\Tools\GP-Split-VPN).
2. Jalankan GP-Split-VPN.exe (klik Yes pada UAC — hak Admin diperlukan untuk
   memuat Wintun, mengatur split route IP, dan membersihkan NRPT wildcard '.').
3. Buka tab "Login & Pengaturan":
   - Portal URL : alamat portal VPN Anda (contoh: vpn.company.com)
   - Email      : email SSO / Entra ID (opsional, untuk login_hint)
   - Username   : ID login Anda
   - Password   : password login (tersimpan terenkripsi Windows DPAPI lokal)
   - Klik "Simpan Pengaturan".
4. Buka tab "IP Whitelist":
   - Isi kolom "IP / CIDR *" (wajib) dan "Catatan (Opsional)".
   - Klik "Simpan & Terapkan" (bisa diterapkan live walau VPN sedang tersambung).
5. Klik tombol "Connect" di kanan atas.
   - Minimize menyembunyikan aplikasi ke system tray (hijau = Connected,
     abu-abu = Disconnected). Klik ikon tray atau jalankan .exe untuk membuka lagi.

BERBAGI KE ORANG LAIN
---------------------
Kirim file GP-Split-VPN-Portable.zip saja — JANGAN ikut menyalin file
gp-split-vpn.json milik Anda.
