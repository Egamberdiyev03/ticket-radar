# Ticket Radar

Temir yo'l, avia va avtobus chiptalari mavjudligini kuzatuvchi Telegram bot. Foydalanuvchi yo'nalish va sanani tanlaydi, bot davriy tekshiradi va mos joy chiqsa xabar yuboradi. Bot chipta sotib olmaydi.

> Serverda avtobus avtoticket.uz, temir yo'l eticket.uzrailpass.uz saytidan haqiqiy ma'lumot bilan ishlaydi. Avia Aviasales'ning narx API'sidan olinadi va token talab qiladi. Tokensiz avia serverda ko'rsatilmaydi, lokal ishga tushirishda esa **Fake provider** bilan ishlaydi (reyslar o'ylab topilgan, `TEST` belgisi bilan chiqadi).

## Serverga o'rnatish

Docker, uning Compose va Buildx qo'shimchalari bor Ubuntu server kerak. Tekshirish:

```bash
docker compose version && docker buildx version
```

Xato chiqsa (masalan, `unknown shorthand flag: 'f' in -f`), qo'shimchalarni o'rnating:

```bash
sudo apt update
if dpkg -s docker-ce >/dev/null 2>&1; then
  sudo apt install -y docker-compose-plugin docker-buildx-plugin
else
  sudo apt install -y docker-compose-v2 docker-buildx
fi
```

Bot o'z bazasi bilan alohida konteynerlarda ishlaydi va tashqariga port ochmaydi. Xotira chegarasi: bot 1 GB, baza 256 MB.

```bash
git clone https://github.com/Egamberdiyev03/ticket-radar.git
cd ticket-radar
cp .env.example .env
nano .env                 # parol va @BotFather bergan token
docker compose -f compose.server.yaml up -d
```

Image GitHub'da yig'iladi (linux/amd64), serverda hech narsa yig'ilmaydi. `unauthorized` yoki `denied` xatosi chiqsa, image hali yopiq: uni [Packages](https://github.com/Egamberdiyev03?tab=packages) sahifasida public qiling yoki quyidagi avtomatik yangilashni sozlang, unga bu kerak emas.

| Vazifa | Buyruq |
| --- | --- |
| Loglarni ko'rish | `docker compose -f compose.server.yaml logs -f bot` |
| Yangilash | `main`'ga merge qiling, qolganini GitHub Actions bajaradi |
| To'xtatish (obunalar saqlanadi) | `docker compose -f compose.server.yaml down` |

Server qayta yonsa, bot o'zi ishga tushadi.

### Admin panel

`/admin` buyrug'i foydalanuvchilar ro'yxati, obunalar statistikasi va saytlar holatini ko'rsatadi, hammaga xabar yuboradi va foydalanuvchini bloklaydi. Uni faqat `ADMIN_CHAT_ID` egasi ishlata oladi, bu har bir bosishda tekshiriladi. Qiymat bo'sh bo'lsa, panel hech kimga ochilmaydi.

1. Botga `/id` yuboring, u chat ID'ingizni aytadi.
2. Serverda `.env` ga yozing (qator allaqachon bo'lsa, qiymatini o'zgartiring) va botni qayta yarating:

   ```bash
   cd ~/ticket-radar
   nano .env                 # ADMIN_CHAT_ID=123456789
   docker compose -f compose.server.yaml --env-file .env --env-file .env.deploy up -d
   ```

`.env.deploy` ni avtomatik yangilash yaratadi, unda ishlab turgan versiya yozilgan. Avtomatik yangilash sozlanmagan bo'lsa, `--env-file` qismlarini yozmang.

Baza foydalanuvchining Telegram'dagi ismi, familiyasi, username'i, chat ID'si va qo'shilgan vaqtini saqlaydi. Ism, familiya va username odam botga yozganda yangilanadi. Hali ismi yo'q eski foydalanuvchilarnikini bot ishga tushganda Telegram'dan so'raydi.

### Avtomatik yangilash

`.github/workflows/ci.yml` har bir pull request'da build va testlarni bajaradi. `main`'ga merge bo'lganda image'ni yig'ib, serverdagi `deploy/deploy.sh` ni ishga tushiradi. Yangi versiya 30 soniya ichida yiqilsa, oldingisi qaytariladi va workflow xato bilan tugaydi. `.env` va obunalar bazasiga tegilmaydi.

Bir marta sozlash:

1. Serverda kalit yarating. Skript ikkita qiymat chiqaradi:

   ```bash
   cd ~/ticket-radar
   git fetch origin main:refs/remotes/origin/main && git checkout --detach origin/main
   deploy/setup.sh
   ```

2. Ularni [Secrets](https://github.com/Egamberdiyev03/ticket-radar/settings/secrets/actions) sahifasida `DEPLOY_KNOWN_HOSTS` va `DEPLOY_SSH_KEY` nomi bilan qo'shing.
3. AWS'da serverning Security Group'ida 22-port GitHub'dan ochiq bo'lsin. GitHub'ning doimiy IP manzili yo'q, shuning uchun manba `0.0.0.0/0` bo'ladi. Oldin serverga parol bilan kirish o'chiqligini tekshiring: `sudo sshd -T | grep passwordauthentication` javobi `no` bo'lsin.
4. [Actions](https://github.com/Egamberdiyev03/ticket-radar/actions/workflows/ci.yml) sahifasida **Run workflow** ni bosing.

Bu kalit serverda faqat `deploy/deploy.sh` ni ishga tushira oladi. Server IP manzili o'zgarsa (Elastic IP bo'lmasa, EC2'ni to'xtatib yoqqanda o'zgaradi), 1 va 2-qadamni takrorlang.

## Kerakli dasturlar

- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)
- Docker (PostgreSQL va integratsion testlar uchun) yoki o'rnatilgan PostgreSQL
- [@BotFather](https://t.me/BotFather) bergan bot tokeni

## Lokal ishga tushirish

Buyruqlar repozitoriy ildizidan bajariladi.

1. PostgreSQL parolini tanlang va bazani ishga tushiring:

   ```bash
   cp .env.example .env      # keyin .env ichidagi parolni almashtiring
   docker compose up -d
   ```

2. Token va ulanish satrini user-secrets'ga yozing. Ular repozitoriydan tashqarida saqlanadi:

   ```bash
   dotnet user-secrets --project src/TicketRadar.Worker set "Telegram:BotToken" "BOTFATHER_TOKENI"
   dotnet user-secrets --project src/TicketRadar.Worker set "ConnectionStrings:Postgres" "Host=localhost;Database=ticket_radar;Username=ticket_radar;Password=ENV_DAGI_PAROL"
   ```

3. Botni ishga tushiring. Baza jadvallari avtomatik yaratiladi:

   ```bash
   dotnet run --project src/TicketRadar.Worker
   ```

   Birinchi ishga tushishda logda `__EFMigrationsHistory` haqida bitta `fail` yozuvi chiqadi. Bu kutilgan holat: baza hali bo'sh, jadvallar shundan keyin yaratiladi.

4. Telegram'da botingizga `/start` yuboring.

user-secrets faqat `Development` muhitida o'qiladi (`dotnet run` uni o'zi yoqadi). Serverda environment variable ishlating:

```bash
export Telegram__BotToken="..."
export ConnectionStrings__Postgres="..."
```

## Avtobus: avtoticket.uz

Sayt o'z sahifalaridan boshqa joydan kelgan API so'rovini rad etadi, ochiq API'si esa yo'q. Shuning uchun bot sahifani haqiqiy brauzerda (Chromium) ochadi va sahifa o'zi yuklagan reyslarni o'qiydi.

- Hech narsa soxtalashtirilmaydi: brauzer o'zini yashirmaydi. Sayt rad etsa yoki tekshiruv (captcha) so'rasa, bot uni aylanib o'tmaydi, kutish vaqtini 1 daqiqadan 1 soatgacha uzaytirib boradi.
- Manba 30 daqiqa javob bermasa, bot obunachilarga yozadi. Tiklanganda ham yozadi.
- Obunalar har 30 soniyada ko'rilsa ham, bitta yo'nalish saytdan ko'pi bilan 3 daqiqada bir marta olinadi, orada saqlangan javob ishlatiladi.
- Sayt egasi bunga alohida ruxsat bermagan. Ko'p odamga ochishdan oldin ulardan rasmiy API yoki ruxsat so'rang.
- Viloyat va bekatlar ro'yxati `src/TicketRadar.Core/Search/BusStops.cs` da. U saytdan 2026-12-24 kuni olingan, yangi bekatlar qo'lda qo'shiladi. Ro'yxat har bir juftlik orasida reys borligini bildirmaydi.

Serverda bu yoqilgan. Lokal yoqish uchun brauzerni bir marta o'rnating (PowerShell 7 kerak), keyin `Avtoticket:Enabled` ni `true` qiling:

```bash
dotnet build
pwsh src/TicketRadar.Worker/bin/Debug/net10.0/playwright.ps1 install chromium
dotnet user-secrets --project src/TicketRadar.Worker set "Avtoticket:Enabled" "true"
```

## Temir yo'l: eticket.uzrailpass.uz

eticket.railway.uz endi shu manzilga yo'naltiradi. Bot saytdagi qidiruv formasini oddiy foydalanuvchidek to'ldiradi va sahifa o'zi olgan poyezdlar ro'yxatini o'qiydi. Avtobus bilan bitta brauzerdan foydalanadi, rad etilganda kutish va obunachiga xabar berish qoidalari ham o'sha.

- Sayt ketma-ket ko'p qidirganni vaqtincha to'sadi, chegarasini aytmaydi. Shuning uchun qidiruvlar orasida 10 soniya, bitta yo'nalish uchun kamida 3 daqiqa kutiladi.
- Saytning oferta va maxfiylik sahifalarida avtomatik so'rovni taqiqlovchi band topilmadi (2026-12-24), lekin alohida ruxsat ham olinmagan.
- Sayt formasida tugmasi bor 16 ta stansiya qo'llanadi: `src/TicketRadar.Infrastructure/Providers/Railway/RailwayStation.cs`.
- 751–788 poyezdlarda (Afrosiyob, Jaloliddin Manguberdi) klass Ekonom, Biznes yoki VIP, qolganlarida vagon turi. Bir turda bir necha narx bo'lsa, sayt kabi eng arzoni ko'rsatiladi.
- Faqat kassada sotiladigan poyezdlar haqida xabar berilmaydi.

Lokal yoqish: brauzer yuqoridagidek o'rnatiladi, so'ng `Railway:Enabled` `true` qilinadi.

## Avia: Aviasales Data API

Bot Travelpayouts'ning rasmiy [Aviasales Data API](https://support.travelpayouts.com/hc/en-us/articles/203956163)'sidan foydalanadi. Bu jonli qidiruv emas: API boshqa foydalanuvchilar oxirgi 48 soatda topgan eng arzon narxni beradi.

- Joy bor-yo'qligi noma'lum, shuning uchun bot "Joy topildi" emas, "Narx topildi" deb yozadi va saytda tekshirishni so'raydi.
- API hujjatiga ko'ra bir kunga odatda bitta, eng arzon chipta keladi. Vaqt filtri shu chiptaga qo'llanadi, qimmatroq reyslar ko'rinmasligi mumkin.
- Kam qidiriladigan yo'nalishlarda narx umuman bo'lmasligi mumkin. Klass API'da ko'rsatilmaydi.
- Bitta yo'nalish 10 daqiqada bir marta so'raladi.

Yoqish:

1. [Travelpayouts](https://www.travelpayouts.com/)'da ro'yxatdan o'ting va profilingizdagi **API token** bo'limidan tokenni oling.
2. Serverda `.env` fayliga `AVIASALES_TOKEN=...` qatorini qo'shing va `docker compose --env-file .env --env-file .env.deploy -f compose.server.yaml up -d` ni bajaring (`.env.deploy` avtomatik yangilashdan keyin paydo bo'ladi, u bo'lmasa shu qismini tashlab keting).

Lokal: `dotnet user-secrets --project src/TicketRadar.Worker set "Aviasales:Token" "TOKEN"`.

Tokenni hech kimga yubormang va git'ga qo'shmang.

## Buyruqlar

| Buyruq | Vazifasi |
| --- | --- |
| `/search` | Transport, yo'nalish, sana va filtrlarni tanlash, so'ng qidirish yoki obuna |
| `/subscriptions` | Faol obunalarni ko'rish va o'chirish |
| `/cancel` | Joriy tanlovni bekor qilish |
| `/id` | O'z chat ID'sini bilish |
| `/admin` | Admin panel, faqat admin uchun |

## Sozlamalar

`src/TicketRadar.Worker/appsettings.json` yoki environment variable (`Polling__Interval` kabi):

| Kalit | Standart | Ma'nosi |
| --- | --- | --- |
| `Telegram:AdminChatId` | yo'q | `/admin` panelini ochadigan odamning chat ID'si |
| `Polling:Interval` | `00:00:30` | Tekshirish oralig'i (kamida 10 soniya). Oldingi tekshiruv tugamasa, keyingisi kutadi |
| `Polling:ProviderTimeout` | `00:01:00` | Bitta so'rov uchun kutish chegarasi |
| `Polling:OutageNotice` | `00:30:00` | Manba qancha javob bermasa, obunachiga aytiladi |
| `Polling:MaxParallelRequests` | `4` | Bir vaqtdagi so'rovlar soni |
| `Subscriptions:MaxPerUser` | `10` | Bir foydalanuvchining faol obunalari (ko'pi bilan 30) |
| `Avtoticket:Enabled` | `false` | Avtobusni haqiqiy saytdan olish |
| `Avtoticket:CacheDuration` | `00:03:00` | Bitta yo'nalish saytdan qancha vaqtda qayta so'raladi |
| `Avtoticket:RequestSpacing` | `00:00:05` | Sahifani ketma-ket ochishlar orasidagi tanaffus |
| `Railway:Enabled` | `false` | Temir yo'lni haqiqiy saytdan olish |
| `Railway:CacheDuration` | `00:03:00` | Bitta yo'nalish saytdan qancha vaqtda qayta so'raladi (kamida 3 daqiqa) |
| `Railway:RequestSpacing` | `00:00:10` | Ketma-ket qidiruvlar orasidagi tanaffus |
| `Aviasales:Token` | bo'sh | Travelpayouts API tokeni. Bo'sh bo'lsa, haqiqiy avia o'chiq |
| `Aviasales:CacheDuration` | `00:10:00` | Bitta yo'nalish API'dan qancha vaqtda qayta so'raladi |
| `Aviasales:RequestSpacing` | `00:00:01` | Ketma-ket so'rovlar orasidagi tanaffus |
| `FakeProviders:Enabled` | `true` | Fake manbalarni ko'rsatish |
| `FakeProviders:ChangeInterval` | `00:10:00` | Fake joylar qancha vaqtda o'zgaradi |

Fake xabarlarni tezroq ko'rish uchun `FakeProviders:ChangeInterval` ni ham `00:00:30` qiling.

## Testlar

```bash
dotnet test
```

Integratsion testlar PostgreSQL'ni Docker'da o'zi ko'taradi. Docker bo'lmasa, mavjud serverni ko'rsating (foydalanuvchi baza yarata olishi kerak):

```bash
export TICKETRADAR_TEST_DB="Host=localhost;Username=postgres;Password=..."
```

## Tuzilishi

| Loyiha | Vazifasi |
| --- | --- |
| `TicketRadar.Core` | Entity'lar, `ITicketProvider`, filtrlash, guruhlash |
| `TicketRadar.Infrastructure` | EF Core, tekshirish sikli, provider'lar |
| `TicketRadar.Worker` | Telegram dialogi va fon xizmatlari |

Xabar yuborish qoidalari:

- Bitta chipta bo'yicha bitta xabar boradi. Joy tugab, yana chiqsa, yangi xabar yuboriladi. Narx o'zgarishi yangi xabar bermaydi.
- Provider xato bersa, uning chiptalari "tugagan" hisoblanmaydi va qolgan provider'lar ishlayveradi.
- Obuna safar kuni Toshkent vaqti bilan tugagach yopiladi.

Botning bir vaqtda faqat bitta nusxasini ishga tushiring.

## Yangi provider qo'shish

1. `ITicketProvider` ni bajaruvchi klass yozing. Xato bo'lsa bo'sh ro'yxat qaytarmang, exception tashlang.
2. `TicketOffer.OfferKey` reys va klassni bildirsin, narx yoki joy soniga bog'liq bo'lmasin.
3. Shahar kodlarini (`Catalog`) manbaning o'z kodlariga aylantiring va `Serves` da faqat manba biladigan shaharlarga `true` qaytaring.
4. Klassni `src/TicketRadar.Infrastructure/DependencyInjection.cs` da ro'yxatdan o'tkazing va kerak bo'lmagan Fake provider qatorini olib tashlang.

Manba kalitlarini ham user-secrets yoki environment variable'da saqlang.

## Migratsiya qo'shish

```bash
dotnet tool restore
dotnet ef migrations add NOM --project src/TicketRadar.Infrastructure --startup-project src/TicketRadar.Infrastructure --output-dir Persistence/Migrations
```
