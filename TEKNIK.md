# FixItNow teknik dokümantasyon

## Kaynak haritası

| Dosya | Sorumluluk |
| --- | --- |
| `backend/Program.cs` | ASP.NET Core, JWT, SQLite, HttpClient, rate limiting, SignalR ve açılış migration'ı |
| `backend/Data.cs` ve `backend/Migrations/` | Entity modelleri, ilişkiler, indeksler ve şema geçmişi |
| `backend/Seed.cs` | 52 arıza senaryosu, başlangıç ve takip soruları, güvenlik sınıfları ve rehberler |
| `backend/Engine.cs` | Türkçe normalizasyon, belirti puanlaması, karar ağacı, kalıcı iş tüketimi ve canlı olaylar |
| `backend/LocalModel.cs` | Yerel Ollama HTTP çağrısı, doğrulanmış kimlikler, fallback ve Process API |
| `backend/Diagnoses.cs` | Analiz, geçmiş, soru ilerleme, iptal, fotoğraf erişimi ve QuestPDF |
| `backend/Files.cs` | Dosya imzası, sınırlar, SkiaSharp ile yeniden kodlama, FileStream ve SHA-256 |
| `backend/Accounts.cs` | BCrypt, JWT, profil, parola değişimi ve hesap silme |
| `backend/Library.cs` | Cihazlar, bakım işçisi, rehberler, puanlama, topluluk ve bildirimler |
| `backend/Management.cs` | Rol korumalı yönetim, moderasyon, katalog düzenleme ve metrikler |
| `frontend/src/analysis.tsx` | Analiz formu, ilerleme, etkileşimli sorular, sonuç ve geçmiş |
| `frontend/src/pages.tsx` | Ana sayfa, hesap, cihaz, bakım, rehber, maliyet ve topluluk sayfaları |
| `frontend/src/management.tsx` | Recharts grafikleri, katalog editörü, moderasyon ve performans |
| `frontend/src/core.tsx` | Axios, oturum, SignalR, bildirim, hata ve yükleme durumları |
| `tests/PlatformTests.cs` | Birim ve gerçek SQLite entegrasyon testleri |

## Sistem seviyesi uygulama

- **Producer–consumer.** `POST /api/analysis` yeni analiz ile `BackgroundJobs` satırını bir işlemde saklar. Sınırlı `Channel<Guid>` tüketicileri uyandırır. Dolu kanaldan eski bir sinyal düşse bile iki saniyelik SQLite taraması bekleyen işi bulur. Başlangıçta yarıda kalan iş yeniden sıraya alınır.
- **TPL ve eşzamanlılık.** `Task.Run` ile varsayılan iki, yapılandırılabilir en fazla dört işçi çalışır. Her işçinin ayrı DI kapsamı ve EF bağlamı vardır. Bir işin sahiplenilmesi SQLite'ta koşullu güncellemeyle gerçekleşir. İşçi içi `ConcurrentDictionary` aynı analizde birden fazla işi eşzamanlı çalıştırmayı önler. Eşzamanlı istemci cevapları işlem ve revizyon kontrolüyle korunur.
- **İptal.** İptal isteği analiz ve iş durumunu SQLite'ta günceller, ardından çalışmakta olan işin bağlantılı `CancellationTokenSource` nesnesini iptal eder. HTTP ve SQL çağrıları token kullanır. İptal edilmiş veya eski revizyon sonucu veritabanına yazılamaz.
- **File I/O.** PNG/JPEG MIME, uzantı, imza, 5 MB ve 16 megapiksel sınırları denetlenir. SkiaSharp görüntüyü en çok 1600 piksele boyutlandırır ve metadata içermeyen dosya üretir. Web kökü dışındaki rastgele isimli dosya `FileStream` ile yazılır. Sunulan dosyanın SHA-256 değeri erişimde yeniden kontrol edilir.
- **Process Management.** Yerel model öncesi Ollama `/api/tags` ile yoklanır. İsteğe bağlı geliştirme modu yalnızca yapılandırılan tam `ollama.exe` yolunu sabit `serve` argümanıyla, kabuksuz başlatır. Uygulama yalnızca kendi başlattığı süreci kapatır.
- **SignalR.** Yetkili kullanıcı veya misafir anahtarıyla analize abone olunabilir. Altı aşama arka plan işlerinde ilgili noktaya gelindiğinde yayınlanır. Yüzde üretilmez. Durum SQLite'ta saklandığından istemci bağlantı koptuğunda API ile durumu alabilir. Bildirim önce veritabanına, sonra ilgili kullanıcıya gönderilir.
- **Bakım işçisi.** Önümüzdeki üç güne gelen ve gecikmiş bakımlar için işlem içinde tek bildirim oluşturulur. Periyodik bakım tamamlanınca bir sonraki görev üretilir.
- **Ölçüm.** `Stopwatch`, tamamlanan iş ve model çağrılarının sürelerini ölçer. Performans ekranı kalıcı iş durumları ve kaydedilmiş dosyalardan hesaplanır.

## Belirti uyumu ve güvenlik

Türkçe harfler ve noktalama normalize edilir. Cihaz türü seçilmemişse anahtar kelime sinyalleriyle tahmin edilir. Her senaryonun belirtileri, eşleşme uzunluğuna ve kelime örtüşmesine göre 18, 21 veya 32 puan üretir. En fazla üç belirti ve 18 puan taban eklenir. Doğrulanmış bir katalog seçimi 12 puan ekleyebilir. Destekleyen cevaplar 12 puan artırır, çelişen cevaplar 13 puan azaltır. Sonuçlar 0–100 arasına sınırlandırılır ve bu değer belirti uyumudur.

Karar düğümleri başlangıç soruları ve bir üst sorunun Evet/Hayır cevabına bağlı takip sorularından oluşur. Önceki cevaba dönmek son cevabı kaldırıp analizi yeni revizyonla kuyruğa alır. Aynı normalize edilmiş soru tekrarlanmaz. Riskli belirtilerde güvenlik katmanı, düşük ve orta riskli önerileri eler ve soru akışını kapatır. Yüksek riskli rehberlerde yalnızca güvenli profesyonel yönlendirme gösterilir.

Ollama yanıtı JSON kimlikleriyle sınırlıdır. Model dışarıdan senaryo, soru veya onarım talimatı ekleyemez. Türkçe sonuç özeti ve rehber adımları, güvenlik kontrolünden geçmiş katalog verilerinden oluşturulur. ONNX görsel modeli kullanılmaz. Fotoğraflar açıklama ve gözlem notuyla birlikte saklanır.

Kayıtlı analizlere yalnızca sahibi erişir. Misafir analizi için sunucuda yalnızca SHA-256 özeti tutulan 256 bit rastgele erişim anahtarı kullanılır ve kayıt 24 saat sonunda temizlenir. JWT, parola değişiminde veya hesabın devre dışı bırakılmasında geçersiz hâle gelir. JWT oturumu çerez kullanmaz. SQL sorguları EF Core veya parametreli komutlar üzerinden yürür. Kullanıcı metinleri React tarafından kaçışlanır. Topluluk gönderileri ve yorumları yönetici onayıyla yayınlanır. API içeriği önbelleğe alınmaz.

Maliyet ekranı ziyaretçinin girdiği parça ve işçilik tutarlarını karşılaştırır. Fiyat sorgusu harici kaynağa gitmez.
