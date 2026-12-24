# Ticket Radar: Chrome kengaytmasi

avtoticket.uz'dagi reyslar sahifasini 3-5 daqiqada bir yangilaydi va bo'sh joy chiqsa Telegramga xabar yuboradi. Chipta sotib olmaydi. Shaxsiy foydalanish uchun.

## O'rnatish

1. Telegramda [@BotFather](https://t.me/BotFather) orqali yangi bot oching, tokenni nusxalang va botingizga `/start` yozing.
2. Chrome'da `chrome://extensions` sahifasini oching va **Developer mode**'ni yoqing.
3. **Load unpacked** tugmasini bosib, shu `extension` papkasini tanlang.
4. Kengaytma belgisini bosing, tokenni kiriting, **Chat ID topish**, keyin **Sinov xabari** tugmasini bosing.

## Ishlatish

1. avtoticket.uz'da yo'nalish va sanani tanlab, reyslar ro'yxatini oching.
2. Kengaytma belgisini bosib, **Shu sahifani kuzatish** tugmasini bosing.
3. Varaqni yopmang. Boshqa varaqlarda ishlayverishingiz mumkin. Bir nechta sahifani ham kuzatsa bo'ladi.

Kompyuter va Chrome yoniq turishi kerak. Varaq yopilsa, kuzatuv to'xtaydi. Brauzer qayta ochilsa, kuzatuv davom etadi.

## Qanday ishlaydi

- Kengaytma faqat sahifada ko'rinib turgan joylar sonini o'qiydi. Saytning API'siga o'zi so'rov yubormaydi va hech narsani soxtalashtirmaydi.
- Har bir reys haqida bir marta xabar beradi. Joy tugab, keyin yana chiqsa, qayta xabar beradi.
- Sayt tekshiruv (captcha) so'rasa, kuzatuv to'xtaydi va Telegramga xabar keladi. Tekshiruvni o'zingiz bajarasiz.
- Sahifa ochilmasa, tekshiruvlar oralig'i bir soatgacha uzayadi. Uchinchi xatoda xabar keladi.
- Token faqat shu brauzerda (`chrome.storage.local`) saqlanadi va faqat `api.telegram.org`'ga yuboriladi.

**Chat ID topish** ishlamasa, bot tokeni boshqa dasturda ham ishlayotgan bo'lishi mumkin. Alohida bot oching yoki Chat ID'ni qo'lda kiriting.

## Testlar

```
npm test
```
