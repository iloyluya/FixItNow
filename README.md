# FixItNow

Türkçe akıllı arıza tespit ve tamir asistanı. Katalogdaki belirtileri değerlendirir, olası nedenleri sıralar ve yanıtlarınıza göre takip soruları sorar. Windows üzerinde aynı sunucuda React arayüzü, ASP.NET Core API ve SQLite veritabanı çalışır.

## Windows'ta çalıştırma

.NET 8 SDK ve Node.js 22.12 veya üzeri gerekir. Visual Studio'da `FixItNow.sln` dosyasını, VS Code'da bu klasörü açabilirsiniz.

PowerShell'i `FixItNow` klasöründe açın:

```powershell
powershell -ExecutionPolicy Bypass -File .\start.ps1
```

Sonra [FixItNow'ı açın](http://localhost:5084). Terminali açık bırakın. Durdurmak için **Ctrl+C** kullanın. İlk açılışta veritabanı migration'ı uygulanır ve arıza senaryoları, karar ağacı soruları ve rehberler eklenir.

### Geliştirme

Bir terminalde proje kökünden:

```powershell
dotnet run --project backend --launch-profile FixItNow
```

İkinci terminalde:

```powershell
cd frontend
npm.cmd ci
npm.cmd run dev
```

Geliştirme arayüzü [5184 portunda](http://localhost:5184) çalışır. Vite, API ve SignalR isteklerini 5084 portuna iletir. Visual Studio'da **FixItNow** profiliyle API'yi başlatabilirsiniz. Geliştirme çalıştırması `backend/App_Data`, tek süreçli paket `publish/App_Data` altında SQLite dosyasını ve görselleri saklar.

## İsteğe bağlı Ollama

Ollama Windows'ta kuruluysa aşağıdaki komutla yerel modeli indirin. Ollama uygulamasını çalıştırın veya ayrı terminalde `ollama serve` komutunu kullanın.

```powershell
ollama pull qwen2.5:3b
```

Varsayılan adres `http://127.0.0.1:11434` ve model `qwen2.5:3b`. `Ollama__Url` ve `Ollama__Model` ortam değişkenleriyle değiştirilebilir. Adres yerel loopback olmalıdır. Ollama kapalıysa veya model hazır değilse kural motoru çalışır. `Ollama__Enabled=false` yaparak yalnızca kural motorunu kullanabilirsiniz.

İsteğe bağlı geliştirme modu, çalışır servis bulamazsa, `Ollama__StartExecutable=true` ve `Ollama__Executable` ile verilen güvenilir, tam Windows `ollama.exe` yolunu kullanarak kendi alt sürecini başlatır. Süreç varsayılan olarak uygulama tarafından başlatılmaz.

Ollama uçları [model listesi](https://docs.ollama.com/api/tags) ve [yapılandırılmış üretim](https://docs.ollama.com/api/generate) belgelerindeki şemayı kullanır.

## Yönetim ve üretim

Yönetici oluşturmak için ilk çalıştırmadan önce aynı terminalde `Admin__Email` ve `Admin__Password` ortam değişkenlerini ayarlayın. Yeni bir e-posta ve en az 12 karakterli bir parola kullanın. Topluluk gönderileri ve yorumları yayınlanmadan önce **Yönetim → Moderasyon** ekranında onaylanır.

Arayüz ve API paketini üretmek için:

```powershell
powershell -ExecutionPolicy Bypass -File .\start.ps1 -PublishOnly
```

Üretimde `ASPNETCORE_ENVIRONMENT=Production`, en az 32 rastgele baytlık `Jwt__Key` ve kalıcı `DataDirectory` ayarlayın. Ardından `publish` klasöründen `dotnet .\FixItNow.Api.dll` komutuyla çalıştırın. Ağ üzerinden erişimde HTTPS ters vekili kullanın. SQLite ve yerel analiz işçisi tek API örneği için yapılandırılmıştır.

## Deneme akışı

1. Ana sayfada “Bilgisayarım açılıyor ama ekran gelmiyor” yazın ve analizi başlatın. Çıkan soruya cevap verip puan değişimini ve **Önceki soruya dön** seçeneğini deneyin.
2. Kayıt olun. Cihaz ekleyip o cihaz üzerinden yeni analiz başlatın. Geçmişte sonucu açın, durumunu değiştirin ve PDF indirin.
3. Fotoğraf ve not ekleyin. Fotoğraf analiz kaydına eklenir; otomatik görsel teşhis uygulanmaz.
4. Bir cihaz için bugün veya önümüzdeki üç güne bakım planlayın. Arka plan taraması en geç bir sonraki yaklaşık 30 saniyelik döngüde bildirim oluşturur.
5. İki maliyet senaryosuna parça ve işçilik bedelleri girin. Toplamlar ve en düşük tutar karşılaştırılır.

## Derleme ve test

```powershell
dotnet build FixItNow.sln
dotnet test FixItNow.sln
dotnet tool restore
dotnet tool run dotnet-ef migrations list --project backend --no-connect
cd frontend
npm.cmd ci
npm.cmd run build
```

Teknik tasarım ve kaynak dosya haritası [TEKNIK.md](TEKNIK.md) dosyasında.

## Ekran görüntüleri

![](docs/ekran-1.png)
![](docs/ekran-2.png)
![](docs/ekran-3.png)
