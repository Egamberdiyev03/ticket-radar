# Ticket Radar

Temir yo'l, avia va avtobus chiptalari mavjudligini kuzatuvchi Telegram bot. Foydalanuvchi yo'nalish va sanani tanlaydi, bot davriy tekshiradi va mos joy chiqsa xabar yuboradi. Bot chipta sotib olmaydi.

> Temir yo'l va avia hozircha **Fake provider** bilan ishlaydi: reyslar, narxlar va joylar o'ylab topilgan va botda `TEST` belgisi bilan chiqadi. Avtobus uchun avtoticket.uz provider'i yozilgan, lekin sayt ruxsatini kutmoqda (pastga qarang), hozircha u ham Fake.

## Kerakli dasturlar

- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)
- Docker (PostgreSQL va integratsion testlar uchun) yoki o'rnatilgan PostgreSQL
- [@BotFather](https://t.me/BotFather) bergan bot tokeni

## Ishga tushirish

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

> **Hali ishlamaydi.** Provider yozilgan, lekin 2026-12-24 dagi sinovda sayt o'z sahifalaridan boshqa joydan kelgan so'rovni rad etdi (`403 Access denied: origin is not allowed`). Haqiqiy ma'lumot olish uchun sayt egasidan API ruxsati kerak. Bot bu cheklovni aylanib o'tmaydi.

Token berilmasa avtobus ham Fake provider bilan ishlaydi. Ruxsat olingach, berilgan tokenni yozing (`Bearer` so'zisiz):

```bash
dotnet user-secrets --project src/TicketRadar.Worker set "Avtoticket:Token" "TOKEN"
```

- Sayt so'rovlar sonini cheklaydi. Shuning uchun tekshirish har 30 soniyada bo'lsa ham, bitta yo'nalish saytdan ko'pi bilan 3 daqiqada bir marta so'raladi, orada saqlangan javob ishlatiladi.
- Viloyat va bekatlar ro'yxati `src/TicketRadar.Core/Search/BusStops.cs` da. U saytdan 2026-12-24 kuni olingan, yangi bekatlar qo'lda qo'shiladi. Ro'yxat har bir juftlik orasida reys borligini bildirmaydi.

## Buyruqlar

| Buyruq | Vazifasi |
| --- | --- |
| `/search` | Transport, yo'nalish, sana va filtrlarni tanlash, so'ng qidirish yoki obuna |
| `/subscriptions` | Faol obunalarni ko'rish va o'chirish |
| `/cancel` | Joriy tanlovni bekor qilish |

## Sozlamalar

`src/TicketRadar.Worker/appsettings.json` yoki environment variable (`Polling__Interval` kabi):

| Kalit | Standart | Ma'nosi |
| --- | --- | --- |
| `Polling:Interval` | `00:00:30` | Tekshirish oralig'i (kamida 10 soniya). Oldingi tekshiruv tugamasa, keyingisi kutadi |
| `Polling:ProviderTimeout` | `00:00:20` | Bitta so'rov uchun kutish chegarasi |
| `Polling:MaxParallelRequests` | `4` | Bir vaqtdagi so'rovlar soni |
| `Subscriptions:MaxPerUser` | `10` | Bir foydalanuvchining faol obunalari (ko'pi bilan 30) |
| `Avtoticket:CacheDuration` | `00:03:00` | Bitta yo'nalish saytdan qancha vaqtda qayta so'raladi |
| `Avtoticket:RequestSpacing` | `00:00:03` | Saytga ketma-ket so'rovlar orasidagi tanaffus |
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
