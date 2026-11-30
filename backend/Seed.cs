using Microsoft.EntityFrameworkCore;

namespace FixItNow;

public static class Seed
{
    public static async Task Apply(FixDb db, IConfiguration configuration)
    {
        if (!await db.DeviceCategories.AnyAsync())
        {
            await using var tx = await db.Database.BeginTransactionAsync();
            var categories = new[] { "Bilgisayar", "Telefon", "Otomobil", "Motosiklet", "Beyaz Eşya", "Küçük Ev Aletleri", "İnternet ve Modem", "Diğer" };
            db.DeviceCategories.AddRange(categories.Select((name, i) => new DeviceCategory { Id = i + 1, Name = name }));
            db.FaultCategories.AddRange(new FaultCategory { Id = 1, Name = "Temel kontrol" },
                new FaultCategory { Id = 2, Name = "Teknik inceleme" }, new FaultCategory { Id = 3, Name = "Servis ve güvenlik" });
            await db.SaveChangesAsync();
            var links = new List<(DecisionTreeNode Root, string Follow, bool OnYes)>();
            foreach (var row in Catalog.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            {
                var f = row.Split('|');
                var risk = f[1] == "1" ? "low" : f[1] == "2" ? "medium" : "high";
                var root = new DecisionTreeNode { Question = f[5], SupportsOnYes = true };
                var scenario = new FaultScenario
                {
                    DeviceCategoryId = int.Parse(f[0]), FaultCategoryId = int.Parse(f[1]), Title = f[2],
                    Risk = risk, Explanation = f[4],
                    Symptoms = f[3].Split(';').Select(t => new FaultSymptom { Text = t }).ToList(),
                    Questions = [root],
                    Guide = new RepairGuide
                    {
                        Title = f[2], Tools = risk == "high" ? "Profesyonel servis" : "Cihaz kullanım kılavuzu",
                        Minutes = risk == "high" ? 0 : 10,
                        Steps = [new() { Order = 1, Text = f[7] }, new() { Order = 2, Text = risk == "high"
                            ? "Cihazı yeniden çalıştırmadan yetkili servise danışın."
                            : "Belirti sürerse cihazın modelini ve gözleminizi kaydedip destek alın." }]
                    }
                };
                db.FaultScenarios.Add(scenario);
                if (risk != "high") links.Add((root, f[6], true));
            }
            await db.SaveChangesAsync();
            foreach (var (root, follow, yes) in links)
                db.DecisionTreeNodes.Add(new DecisionTreeNode { ParentId = root.Id, FaultScenarioId = root.FaultScenarioId,
                    WhenYes = yes, SupportsOnYes = true, Question = follow });
            await db.SaveChangesAsync();
            await tx.CommitAsync();
        }
        var email = configuration["Admin:Email"]?.Trim().ToLowerInvariant();
        var password = configuration["Admin:Password"];
        if (!string.IsNullOrWhiteSpace(email) && Accounts.ValidPassword(password, 12) && !await db.Users.AnyAsync(x => x.Email == email))
        {
            db.Users.Add(new User { Name = "Sistem Yöneticisi", Email = email, Hash = BCrypt.Net.BCrypt.HashPassword(password!, 12), Role = "Admin" });
            await db.SaveChangesAsync();
        }
    }

    private const string Catalog = """
1|1|Ekran giriş kaynağı uyumsuz|ekran gelmiyor;görüntü yok;siyah ekran;monitör|Harici ekran yanlış görüntü girişini bekliyor olabilir.|Bilgisayar çalışırken ekran tamamen siyah mı?|Monitörün güç ışığı yanıyor mu?|Harici monitörün giriş kaynağını HDMI veya DisplayPort bağlantınıza göre seçin.
1|1|Görüntü kablosu temassız|ekran gelmiyor;monitör sinyal yok;kablo;hdmi|Harici ekran kablosu tam oturmuyor olabilir.|Monitörde sinyal yok uyarısı var mı?|Sorun kablo hareket ettirildiğinde değişiyor mu?|Cihazları kapatarak dış görüntü kablosunun iki ucunu kontrol edin.
1|2|Başlatma sırasında depolama hatası|önyükleme yok;disk bulunamadı;boot device|Başlangıç diski tanınmıyor olabilir.|Açılışta disk bulunamadı uyarısı var mı?|Hata her açılışta tekrarlanıyor mu?|Hata kodunu kaydedin ve önemli dosyalar için servisten yedekleme desteği alın.
1|1|Çok sayıda başlangıç uygulaması|bilgisayar yavaş;geç açılıyor;başlangıç|Arka plan uygulamaları açılışı geciktirebilir.|Masaüstü açıldıktan sonra cihaz hızlanıyor mu?|Sorun yeni bir uygulama kurulduktan sonra mı başladı?|Görev Yöneticisinde başlangıç uygulamalarını inceleyin ve tanıdığınız gereksiz uygulamaları devre dışı bırakın.
1|1|Depolama alanı dolu|disk dolu;yer yok;bilgisayar yavaş|Boş alan azaldığında güncellemeler ve uygulamalar yavaşlayabilir.|Disk dolu bildirimi görülüyor mu?|Güncelleme sırasında boş alan uyarısı çıkıyor mu?|Sistem depolama ayarından alan kullanımını inceleyin ve kişisel dosyaları yedeklemeden silmeyin.
1|2|Soğutma hava akışı engeli|bilgisayar ısınıyor;fan çok sesli;yükte kapanıyor|Havalandırma açıklıkları kapanmış olabilir.|Isı ağır uygulamada artıyor mu?|Sorun sert ve düz bir yüzeyde de oluyor mu?|Cihazı kapatın, soğumasını bekleyin ve dış hava kanallarını kapatmadan sert bir zeminde kullanın.
1|1|Kablosuz klavyede pil veya bağlantı|klavye çalışmıyor;tuş basmıyor;kablosuz klavye|Klavye pili veya kablosuz eşleşme sorunu olabilir.|Klavye kablosuz mu?|Klavyenin durum ışığı sönük mü?|Üretici kılavuzundaki pil ve Bluetooth bağlantı adımlarını kontrol edin.
2|1|Şarj kablosu veya adaptör arızası|şarj olmuyor;şarj kesiliyor;kablo;adaptör|Uyumlu güç aksesuarı cihaza yeterli enerji ulaştıramıyor olabilir.|Telefon şarja takılınca pil simgesi hiç görünmüyor mu?|Kablo başka uyumlu cihazda da çalışmıyor mu?|Görünür hasar yoksa üretici onaylı başka bir kablo ve adaptör deneyin.
2|2|Şarj bağlantı noktası temassız|şarj olmuyor;soket;şarj kesiliyor;oynayınca|Bağlantı noktası servis incelemesi gerektirebilir.|Kabloyu hareket ettirince şarj geliyor mu?|Birden fazla uyumlu kabloyla aynı belirti var mı?|Kabloyu zorlamayın ve şarj girişine metal cisim sokmayın.
2|3|Pil şişmesi veya ısıl olay|şişmiş pil;batarya şişti;telefon duman;batarya çok sıcak|Şişme, duman veya yoğun ısı batarya güvenliği riski oluşturur.|Arka kapak kabarmış mı?||Şarj etmeyi bırakın ve cihaza baskı uygulamayın. Dumanda uzaklaşın ve acil yardım isteyin.
2|1|Uygulama kaynaklı pil tüketimi|pil çabuk bitiyor;batarya hızlı;şarj çabuk|Bir uygulama arka planda yoğun pil tüketiyor olabilir.|Pil tüketimi son uygulama kurulumundan sonra arttı mı?|Pil kullanımında tek uygulama yüksek görünüyor mu?|Pil kullanım ekranını inceleyip gereksiz arka plan çalışmasını kısıtlayın.
2|2|Kırık ekran koruması veya panel|ekran kırıldı;dokunmatik çalışmıyor;cam çatlak|Kırık yüzey veya iç panelde hasar olabilir.|Ekranda görünür çatlak var mı?|Görüntüde çizgi veya kararma var mı?|Kırık bölgeye dokunmayın ve ekrana baskı uygulamadan servise başvurun.
2|1|Ses çıkışı yanlış seçilmiş|telefon ses yok;hoparlör çalışmıyor;ses gelmiyor|Ses Bluetooth aygıtına yönlendirilmiş olabilir.|Bluetooth açık mı?|Kulaklığı ayırınca ses geri geliyor mu?|Bluetooth ses aygıtlarını ayırın ve medya sesini düşükten başlayarak kontrol edin.
2|1|Uygulama izin sorunu|kamera çalışmıyor;mikrofon çalışmıyor;izin|İlgili uygulamanın cihaz erişim izni kapalı olabilir.|Sorun yalnızca bir uygulamada mı?|Sistem kamera uygulaması çalışıyor mu?|Cihazın ayarlarından uygulamanın kamera veya mikrofon iznini kontrol edin.
3|2|Düşük 12 V akü gerilimi|araba çalışmıyor;marş almıyor;tık sesi;akü|Düşük akü gerilimi marş sorununa neden olabilir.|Marşta tek tık sesi duyuluyor mu?|Gösterge ışıkları marşta belirgin sönüyor mu?|Belirtileri yol yardımıyla paylaşın. Aracın elektrik sistemini sökmeyin.
3|3|Fren sistemi uyarısı|fren tutmuyor;fren lambası;fren uyarısı;pedal boş|Frenleme güvenliği etkilenebilir.|Fren uyarısı araç çalışırken devam ediyor mu?||Güvenli bir yerde durun. Aracı kullanmadan yol yardımı isteyin.
3|3|Motor aşırı sıcaklık uyarısı|hararet;motor ısınıyor;buhar;soğutma uyarısı|Motor sıcaklığı güvenli aralığın üzerine çıkmış olabilir.|Hararet göstergesi uyarı veriyor mu?||Güvenli yerde durun ve motoru kapatın. Sıcakken soğutma kapağını açmayın.
3|2|Düşük lastik basıncı göstergesi|lastik uyarısı;tpms;lastik basıncı|Bir veya daha fazla lastiğin basıncı düşük olabilir.|Gösterge düşük lastik basıncını bildiriyor mu?|Lastikte gözle görülür inme var mı?|Aracı güvenli yerde durdurun. Belirgin inme veya hasarda yol yardımı isteyin.
3|3|Motorda yağ basıncı uyarısı|yağ lambası;yağ basıncı;kırmızı yağ|Yağ basıncı sorunu araç hareketini güvensiz hâle getirebilir.|Kırmızı yağ basıncı ışığı yanıyor mu?||Aracı güvenli yerde durdurun, motoru kapatın ve yol yardımı isteyin.
3|1|Klima kontrol ayarı|araba klima soğutmuyor;klima sıcak;hava sıcak|Soğutma düğmesi, sıcaklık veya hava yönü yanlış ayarlanmış olabilir.|Hava üfleniyor fakat soğuk değil mi?|Klima düğmesi açık mı?|Park hâlindeyken klima göstergesini ve kabin sıcaklık ayarını kontrol edin.
3|3|Yakıt kokusu veya sızıntı|benzin kokusu;yakıt sızıntısı;mazot akıyor|Yakıt sızıntısı yangın riski oluşturur.|Yakıt kokusu sürekli mi?||Güvenli şekilde uzaklaşın ve yol yardımı çağırın. Aracı yeniden çalıştırmayın.
4|1|Marş güvenlik koşulu|motosiklet çalışmıyor;marş dönmüyor;yan ayak;stop düğmesi|Stand veya motor durdurma konumu marşa izin vermeyebilir.|Marş düğmesine basınca motor dönmüyor mu?|Yan ayak açık mı?|Kullanım kılavuzundaki normal başlatma koşullarını kontrol edin. Güvenlik anahtarlarına müdahale etmeyin.
4|2|Motosiklet akü zayıflığı|motosiklet çalışmıyor;akü;gösterge sönüyor|Akü zayıf olduğunda göstergeler marşta sönükleşebilir.|Gösterge açılıyor mu?|Marşa basarken gösterge sönüyor mu?|Belirtiyi ve motosiklet modelini servisle paylaşın.
4|3|Zincir veya aktarma sorunu|zincir gevşek;zincir atıyor;zincir kopuk|Aktarma sorunu sürüş sırasında zincirin ayrılmasına yol açabilir.|Zincirde görünür hasar var mı?||Motosikleti sürmeyin. Aktarma sistemini profesyonel servise kontrol ettirin.
4|3|Motosiklet freni zayıf|fren tutmuyor;fren kolu boş;fren uyarısı|Fren tepkisindeki değişiklik sürüş güvenliğini etkiler.|Fren kolu normalden fazla hareket ediyor mu?||Sürüşe devam etmeyin ve profesyonel destek alın.
4|3|Ön bölümde çatlak veya sarsıntı|gidon titriyor;maşa çatlak;ön teker yalpalıyor|Ön takım hasarı yön kontrolünü etkileyebilir.|Görünür çatlak veya yamulma var mı?||Motosikleti kullanmayın. Taşıma için yol yardımı isteyin.
4|2|Korna veya aydınlatma çalışmıyor|far yanmıyor;korna çalışmıyor;sinyal yok|Aydınlatma ve işaret sistemi kontrol gerektirir.|Far veya sinyal hiç çalışmıyor mu?|Sorun birden fazla lambada mı?|Trafiğe çıkmadan arızayı yetkili servise bildirin.
5|1|Çamaşır makinesi yük dengesizliği|çamaşır makinesi sıkmıyor;vuruyor;dengesiz|Tek parça ağır çamaşır tamburda dengesizlik oluşturabilir.|Sorun tek ağır parça yıkamada mı oluyor?|Daha dengeli yükte belirti kayboluyor mu?|Program bittiğinde ve kapak açıldığında yükü kullanım kılavuzuna göre dengeleyin.
5|2|Çamaşır makinesi tahliye sorunu|su boşalmıyor;içinde su;çamaşır makinesi tahliye|Tahliye yolu veya pompa incelenmelidir.|Program sonunda tamburda su kalıyor mu?|Tahliye hata kodu görünüyor mu?|Kapağı zorlamayın ve su kaçağı varsa cihazı kullanmadan servise danışın.
5|1|Buzdolabı kapısı tam kapanmıyor|buzdolabı soğutmuyor;kapı açık;conta|Kapı kapanmadığında soğuk hava kaçabilir.|Kapı kapalıyken aralık görünüyor mu?|İçeride bir kap kapıyı itiyor mu?|Rafların ve ürünlerin kapının kapanmasını engellemediğini kontrol edin.
5|2|Buzdolabı soğutma yetersizliği|dolap sıcak;buzdolabı soğutmuyor;motor sesi|Sıcaklık ayarı veya soğutma grubu sorunlu olabilir.|Soğutma her iki bölümde de azaldı mı?|Ayarı kılavuza göre kontrol ettiğinizde sorun sürdü mü?|Kılavuzdaki sıcaklık ayarını kontrol edin. Soğutucu devreyi açmadan servis isteyin.
5|1|Bulaşık makinesi püskürtme yolu engeli|bulaşık lekeli;bulaşık yıkamıyor;bardaklar kirli|Sepetteki büyük parçalar su dağılımını engelleyebilir.|Kir yoğun olarak bir sepette mi kalıyor?|Uzun bir mutfak gereci kolu engelliyor mu?|Makine kapalıyken sepet yerleşimini kılavuza uygun düzenleyin.
5|3|Fırın veya ocakta gaz kokusu|gaz kokusu;gaz kaçağı;doğalgaz kokusu|Gaz kaçağı ihtimalinde kıvılcım ve alev tehlikelidir.|Gaz kokusu hissediliyor mu?||Elektrik düğmelerine dokunmadan alandan çıkın. Güvenli bir yerden acil arıza hattına ulaşın.
5|3|Beyaz eşyada elektrik veya yanık kokusu|yanık kokusu;kıvılcım;sigorta atıyor;elektrik çarpması|Elektrik arızası veya ısınma güvenlik riski oluşturabilir.|Yanık kokusu makine çalışırken mi başladı?||Cihazı kullanmayı bırakın ve güvenli şekilde uzaklaşın. Yetkili uzman çağırın.
6|1|Su ısıtıcısı taban bağlantısı|su ısıtıcısı çalışmıyor;kettle;ışık yanmıyor|Kap tabana tam oturmamış olabilir.|Kap tabana gevşek oturuyor mu?|Tabana doğru yerleşince ışık geliyor mu?|Fiş çekiliyken kuru su ısıtıcısını üretici kılavuzuna göre tabana yerleştirin.
6|1|Elektrikli süpürgede dolu hazne|süpürge çekmiyor;çekiş az;toz haznesi|Dolu hazne hava akışını düşürebilir.|Hazne dolu göstergesi var mı?|Hazne boşaltılınca çekiş artıyor mu?|Fişi çekin ve hazneyi üretici kılavuzuna göre boşaltın.
6|1|Kahve makinesi su deposu oturmamış|kahve su gelmiyor;depo;su ışığı|Su kabı yuvasına tam yerleşmemiş olabilir.|Su deposu dolu olduğu hâlde uyarı yanıyor mu?|Depo yeniden yerleşince uyarı kayboluyor mu?|Cihazın soğumasını bekleyip su deposunun kılavuza uygun yerleştiğini kontrol edin.
6|2|Blender motoru korumaya geçmiş|blender durdu;motor durdu;karıştırıcı çalışmıyor|Ağır yük ısıl korumayı tetikleyebilir.|Cihaz uzun süre çalıştıktan sonra mı durdu?|Soğuduktan sonra da düğmeye yanıt vermiyor mu?|Fişi çekin ve soğumaya bırakın. Bıçaklara veya motor gövdesine müdahale etmeyin.
6|2|Ütüde düzensiz ısıtma|ütü ısınmıyor;ısınma yok;ütü buhar yok|Isı ayarı veya servis gerektiren bileşen arızası olabilir.|Isı ayarı doğruyken ışık sönük mü?|Belirti soğuk başlangıçta da görülüyor mu?|Ütüyü kapatıp güvenli yerde soğutun. Kabloyu ve gövdeyi açmayın.
6|3|Cihaz kablosunda görünür hasar|kablo eridi;çıplak tel;yanık kokusu;fiş karardı|Hasarlı elektrik kablosu yangın ve çarpılma riski taşır.|Kabloda erime veya açık tel var mı?||Cihazı kullanmayın ve hasarlı kabloya dokunmayın. Yetkili servise ulaşın.
7|1|Kablosuz ağ bağlantı sorunu|wifi bağlanmıyor;wi fi;ağ görünmüyor;kablosuz|Sorun cihazın kablosuz ayarı veya ağ erişimi olabilir.|Ağ diğer cihazlarda görünüyor mu?|Sorun sadece bir cihazda mı?|Uçak modunu ve Wi-Fi ayarını kontrol edip doğru ağı yeniden seçin.
7|1|İnternet sağlayıcısı bağlantı kesintisi|internet yok;modem;dsl ışığı;los kırmızı|Sağlayıcı bağlantısı kurulamadığında yerel ağ çalışmaya devam edebilir.|Birden fazla cihazın interneti kesildi mi?|Modemde bağlantı ışığı sönük veya kırmızı mı?|Bağlantı ışığını not edin ve internet sağlayıcınızın arıza kanalını kontrol edin.
7|1|Wi-Fi kapsama sorunu|wifi zayıf;uzakta çekmiyor;bağlantı kopuyor|Duvar ve mesafe kablosuz sinyali düşürebilir.|Modeme yakınken bağlantı düzeliyor mu?|Sorun belirli odalarda mı görülüyor?|Modemi kapalı dolap dışına ve daha merkezi bir noktaya yerleştirin.
7|1|Ethernet bağlantısı algılanmıyor|ethernet;kablolu internet;ağ kablosu;lan|Ağ kablosu veya port bağlantısı algılanmıyor olabilir.|Ağ kablosu takılıyken bağlantı ışığı sönük mü?|Başka uyumlu kabloyla belirti sürüyor mu?|Harici Ethernet kablosunun iki ucunun sağlam oturduğunu kontrol edin.
7|1|Yüksek ağ trafiği|internet yavaş;gecikme yüksek;ping;indirme|Aynı anda yapılan aktarım kullanılabilir kapasiteyi azaltabilir.|Büyük indirme durunca bağlantı düzeliyor mu?|Gecikme evde yoğun kullanımda artıyor mu?|İndirme ve bulut eşitlemesini geçici durdurup yeniden ölçün.
7|2|Modem tekrar başlatma döngüsü|modem kapanıyor;modem reset;ışıklar tekrar|Güç bağlantısı veya modem donanımı düzenli kesintiye neden olabilir.|Tüm ışıklar kapanıp tekrar yanıyor mu?|Sorun modem ısındığında artıyor mu?|Hava açıklıklarının kapalı olmadığını gözleyin ve sağlayıcıdan donanım kontrolü isteyin.
8|1|Bluetooth aygıtı eşleşmiyor|bluetooth bağlanmıyor;eşleşmiyor;hoparlör bağlantı|Aygıt başka cihazla bağlı olabilir veya eşleşme modu kapalıdır.|Aygıt listede görünmüyor mu?|Başka cihazdan bağlantıyı kesince görünüyor mu?|Aygıtın kılavuzuna göre eşleştirme modunu açın.
8|1|Yazıcı çevrimdışı|yazıcı basmıyor;çevrimdışı;kuyruk|Uygulama yanlış yazıcıyı seçmiş olabilir veya kuyruk durmuş olabilir.|Yazıcı çevrimdışı görünüyor mu?|Seçili yazıcı adı cihazınıza uyuyor mu?|Yazdırma ayarından doğru yazıcıyı seçip kuyruk durumunu kontrol edin.
8|1|Uzaktan kumanda pil zayıflığı|kumanda çalışmıyor;kumanda algılamıyor|Kumanda pili bitmiş veya kutuplar yanlış yerleşmiş olabilir.|Kumandada tepki ışığı yok mu?|Yeni pille tepki geliyor mu?|Kılavuzdaki pil türünü ve kutup işaretlerini kontrol edin.
8|1|Akıllı saatte temas yüzeyi kirli|akıllı saat şarj olmuyor;saat şarj;manyetik şarj|Şarj yüzeyinde temas zayıflamış olabilir.|Şarj standında simge görünmüyor mu?|Saat standa tam oturuyor mu?|Bağlantıyı kestikten sonra yüzeydeki kuru tozu yumuşak bezle alın.
8|2|Harici diskte bağlantı veya yazma hatası|harici disk görünmüyor;usb disk;dosya açılmıyor|Harici diskin bağlantısı veya dosya sistemi sorunlu olabilir.|Disk başka portta görünmüyor mu?|Diskten tekrar eden mekanik ses geliyor mu?|Önemli veriler varsa biçimlendirmeyin, veri kurtarma servisine danışın.
8|1|Projektör giriş kaynağı ayarı|projektör sinyal yok;projeksiyon görüntü yok|Projektörde yanlış giriş seçilmiş olabilir.|Projektör menüsü görüntüleniyor mu?|HDMI girişi doğru seçili mi?|Projektörün kaynak düğmesiyle kablonun takılı olduğu girişi seçin.
""";
}