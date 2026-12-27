<div dir="rtl">

# راهنمای مدیر سیستم OnlineShop

[English](en.md) · [راهنمای مدیر فروشگاه](../admin-guide/fa.md) · [راهنمای مشتری](../user-guide/fa.md) ·
[ارسال ایمیل (SPF، DKIM، DMARC)](email.fa.md) · [مرجع فنی: deploy/README.md](../../deploy/README.md) (انگلیسی)

این راهنما برای کسی است که فروشگاه را نصب و نگه‌داری می‌کند: سرور، دامنه، پیکربندی، پشتیبان‌گیری، به‌روزرسانی و
پایش. کار روزانهٔ فروشگاه (کالا، سفارش، کارکنان) در [راهنمای مدیر فروشگاه](../admin-guide/fa.md) آمده است.

## ۱. چه چیزی اجرا می‌شود

هر فروشگاه یک نسخه از یک مجموعهٔ کوچک کانتینر است:

| بخش | کار | دسترسی از |
|---|---|---|
| `db` | PostgreSQL 18: همهٔ داده‌ها، و کلیدهایی که نشست‌ها و پیوندها را امضا می‌کنند | فقط درون مجموعه |
| `api` | API با ASP.NET Core: همهٔ قواعد، قیمت‌ها، پرداخت‌ها، ایمیل‌ها و کارهای پس‌زمینه | فقط درون مجموعه |
| `web` | فروشگاه و پنل مدیریت (Next.js)؛ درخواست‌های `/api/*` را به API می‌فرستد | `127.0.0.1:WEB_PORT` (پیش‌فرض 3000) |
| `backup` | پشتیبان روزانهٔ پایگاه داده و فایل‌ها، آزموده با بازیابی آزمایشی | فقط درون مجموعه |
| `search` | OpenSearch اختیاری (profile `search`) | فقط درون مجموعه |

فقط پورت وب منتشر می‌شود، آن هم فقط روی نشانی loopback. یک reverse proxy روی خود سرور (nginx، Caddy یا IIS) TLS را
برقرار می‌کند و درخواست‌ها را به آن می‌فرستد. همهٔ فروشگاه‌ها از همان imageها استفاده می‌کنند؛ هرچه مخصوص یک فروشگاه
است در یک فایل env است.

**نیازمندی‌ها:** سرور لینوکس ۶۴ بیتی (یا ویندوز، بخش ۹) با ۲ هستهٔ پردازنده، ۴ گیگابایت حافظه (با OpenSearch همراه ۸
گیگابایت) و فضای دیسک برای پایگاه داده، فایل‌ها و حدود دو هفته پشتیبان. Docker Engine نسخهٔ ۲۴ به بالا با افزونهٔ
Compose. یک دامنه که DNS آن در اختیار شماست.

## ۲. نصب روی لینوکس

<div dir="ltr">

```bash
# Docker Engine and the Compose plugin: https://docs.docker.com/engine/install/ (or your distribution's packages)
git clone <repository> /opt/onlineshop && cd /opt/onlineshop
cp deploy/.env.example deploy/.env && chmod 600 deploy/.env
nano deploy/.env                      # section 3
docker compose -f deploy/docker-compose.yml --env-file deploy/.env up -d      # pulls REGISTRY/IMAGE_TAG
# or build the images on this server instead of pulling them:
docker compose -f deploy/docker-compose.yml --env-file deploy/.env up -d --build
docker compose -f deploy/docker-compose.yml --env-file deploy/.env ps
```

</div>

در نخستین اجرا، API جدول‌های پایگاه داده، نقش‌ها و نخستین حساب مدیر (`ADMIN_EMAIL` و `ADMIN_PASSWORD`) را می‌سازد.
در `https://<دامنه>/<زبان>/account/login` وارد شوید، رمز عبور را عوض کنید و ورود دومرحله‌ای را روشن کنید (صفحهٔ
حساب). پنل مدیریت در `/<زبان>/admin` است.

### دامنه و TLS

۱. رکوردهای `A`/`AAAA` دامنه (و `www` اگر می‌خواهید به دامنهٔ اصلی برگردد) را به سرور اشاره دهید.

۲. گواهی بگیرید، مثلاً با certbot: `certbot certonly --nginx -d shop.example.com -d www.shop.example.com`.

۳. [deploy/nginx.conf](../../deploy/nginx.conf) را پیکربندی سایت کنید: HTTP و `www` را به یک نشانی اصلی `https://`
می‌فرستد (موتورهای جستجو باید یک نشانی ببینند)، بارگذاری تا ۵۲ مگابایت را می‌پذیرد و به `127.0.0.1:3000` می‌فرستد.
سپس nginx را دوباره بارگذاری کنید.

۴. در دیوار آتش فقط پورت‌های 80 و 443 (و SSH) را باز کنید.

`SITE_URL` باید دقیقاً همان نشانی اصلی باشد (`https://shop.example.com`، بدون `/` پایانی): ایمیل‌ها، نقشهٔ سایت،
نشانی بازگشت از درگاه پرداخت و بررسی مبدأ درخواست‌ها (CSRF) همه از آن استفاده می‌کنند.

## ۳. پیکربندی

همه‌چیز در `deploy/.env` است و [deploy/.env.example](../../deploy/.env.example) هر مقدار را توضیح می‌دهد. این فایل
رمزها را دارد: فقط برای root خواندنی باشد، هرگز در Git نرود، و یک نسخه از آن جای امنی نگه داشته شود (در
پشتیبان‌ها **نیست**). پس از هر تغییر: `docker compose ... up -d` (فقط کانتینرهای تغییرکرده دوباره راه می‌افتند).

| گروه | مقدارها | نکته |
|---|---|---|
| فروشگاه | `STORE_NAME`، `STORE_LOCALES`، `DEFAULT_LOCALE`، `SITE_URL`، `STORE_CURRENCY`، `PHONE_REGION`، `SHIPPING_COUNTRIES` | وقتی کالاها قیمت دارند ارز پایه را عوض نکنید: قیمت‌ها به همان ارز ذخیره شده‌اند و تبدیل نمی‌شوند. |
| امنیت | `RATE_LIMIT_PER_MINUTE`، `RATE_LIMIT_AUTH_PER_MINUTE` | شمار درخواست‌های API در دقیقه از نشانی یک بازدیدکننده (پیش‌فرض ۳۰۰)، و برای ورود، ثبت‌نام و کد پیامکی (پیش‌فرض ۲۰؛ به ازای نشانی، و پس از ورود به ازای هر حساب). صفحه‌هایی که سرور وب می‌سازد شمرده نمی‌شوند. اگر مشتریان زیادی یک نشانی دارند (اینترنت همراه، اداره) و پیام «درخواست‌های زیاد» می‌بینند، بالاتر ببرید. |
| سفارش | `ORDER_PAYMENT_MINUTES` | مدتی که سفارش پرداخت‌نشده کالاهایش را نگه می‌دارد و پس از آن لغو می‌شود (پیش‌فرض ۱۵). فروشگاهی که کارت‌به‌کارت را دستی تأیید می‌کند: تا ۱۴۴۰ (یک روز). |
| ایندکس شدن | `SEO_ALLOW_INDEXING` | فقط روی فروشگاه واقعی `true`؛ نسخه‌های آزمایشی `false` می‌مانند (همه‌جا noindex). |
| حساب‌ها | `AUTH_EMAIL_SIGN_UP`، `AUTH_PHONE_SIGN_UP`، `GUEST_CHECKOUT`، `REQUIRE_STAFF_TWO_FACTOR` | وقتی همهٔ همکاران برنامهٔ احراز هویت دارند، `REQUIRE_STAFF_TWO_FACTOR=true` توصیه می‌شود. |
| ایمیل | `EMAIL_*`، `SMTP_*` | لازم است: تأیید حساب، بازیابی رمز عبور، ایمیل سفارش. [ارسال ایمیل](email.fa.md) را ببینید. |
| پیامک | `SMS_PROVIDER` و کلیدهایش | اختیاری. بدون آن، ورود با شمارهٔ موبایل و پیامک سفارش خاموش است. |
| پرداخت | `ZARINPAL_*`، `MELLAT_*`، `SADAD_*`، `STRIPE_*`، `PAYPAL_*` | اختیاری؛ هر درگاه فقط با کلیدهایش نمایش داده می‌شود. بدون درگاه، کارکنان پرداخت را دستی ثبت می‌کنند. |
| ورود با حساب‌های دیگر | `GOOGLE_*`، `FACEBOOK_*`، `MICROSOFT_*` | اختیاری؛ برای فروشگاه میزبانی‌شده در ایران خالی بگذارید. |
| Web Push | `WEBPUSH_*` | اختیاری؛ کلیدها را یک بار بسازید (توضیح در فایل) و نگه دارید. |
| جستجو | `SEARCH_*` | اختیاری؛ [deploy/README.md](../../deploy/README.md#search-engine-optional). |
| جستجوی تصویری | `IMAGE_SEARCH`، `IMAGE_SEARCH_MODELS` | `true` دکمهٔ عکس را در کادر جستجو می‌آورد، وقتی فایل مدل در `IMAGE_SEARCH_MODELS` باشد (پیش‌فرض `./models` کنار فایل compose). پایین‌تر. |
| دستیار هوشمند | `ASSISTANT_PROVIDER`، `ASSISTANT_URL`، `ASSISTANT_MODEL`، `ASSISTANT_MAX_CONCURRENT`، `ASSISTANT_TIMEOUT_SECONDS`، `ASSISTANT_CUSTOMER_QUESTIONS`، `ASSISTANT_GUEST_QUESTIONS`، `ASSISTANT_SHOP_QUESTIONS`، `OLLAMA_IMAGE`، `OLLAMA_KEEP_ALIVE` | `ASSISTANT_PROVIDER=Ollama` دستیار را روشن می‌کند؛ مقدارهای QUESTIONS سقف پرسش در روزند. پایین‌تر. |
| پشتیبان | `BACKUP_TIME`، `BACKUP_KEEP_DAYS`، `BACKUP_DIR` | بخش ۵. |
| وب | `WEB_PORT`، `WEB_BIND`، `REVALIDATE_SECRET` | `REVALIDATE_SECRET`: یک مقدار تصادفی بلند. |
| imageها | `REGISTRY`، `IMAGE_TAG`، `POSTGRES_IMAGE` | `IMAGE_TAG` نسخه را ثابت می‌کند (مثلاً `1.0.0`)؛ بخش ۶. |

کارکنان فروشگاه بعداً در پنل مدیریت می‌توانند آنچه پیکربندی فراهم کرده **خاموش** کنند (ولی هرگز چیزی را روشن
نمی‌کنند): روش‌های ثبت‌نام، خرید مهمان، هر درگاه، هر ورود بیرونی و پیامک. کلیدها و رمزهای عبور هرگز در پنل دیده
نمی‌شوند.

### درگاه‌های پرداخت

- **زرین‌پال، ملت، سداد:** بانک یا زرین‌پال دامنه و IP سرور فروشگاه را ثبت می‌کند و فروشگاه باید در ایران میزبانی
  شود. قیمت‌ها به ریال یا تومان. زرین‌پال را نخست با `ZARINPAL_SANDBOX=true` بیازمایید.
- **Stripe:** یک webhook در `https://<دامنه>/api/v1/payments/stripe/webhook` برای رویدادهای
  `checkout.session.completed` و `checkout.session.expired` بسازید و کلید امضای آن را در `STRIPE_WEBHOOK_SECRET`
  بگذارید. با کلید `sk_test_…` بیازمایید.
- **PayPal:** یک برنامهٔ REST، و یک webhook در `https://<دامنه>/api/v1/payments/paypal/webhook` برای
  `CHECKOUT.ORDER.APPROVED` و `PAYMENT.CAPTURE.COMPLETED`؛ شناسهٔ آن در `PAYPAL_WEBHOOK_ID`. با
  `PAYPAL_SANDBOX=true` و یک برنامهٔ sandbox بیازمایید.

پرداخت فقط پس از تأیید سرور با درگاه حساب می‌شود؛ بازگشت مرورگر به‌تنهایی هرگز سفارشی را پرداخت‌شده نمی‌کند.

### پیامک

`SMS_PROVIDER=Kavenegar` یا `SmsIr` (ایران) یا `Twilio` (جاهای دیگر). کاوه‌نگار و SMS.ir کد را فقط با قالب «verify»
می‌فرستند که در پنل آن‌ها می‌سازید (توضیح‌های `.env.example`)؛ پیامک‌های سفارش قالب خودشان را می‌خواهند یا فرستاده
نمی‌شوند.

### ورود با حساب‌های دیگر

نشانی بازگشت `https://<دامنه>/api/v1/account/external/<google|facebook|microsoft>/oauth-callback` را در کنسول
سرویس‌دهنده ثبت کنید و شناسه و رمز آن را تنظیم کنید. سرویسی که کلید ندارد هرگز نمایش داده نمی‌شود.

### جستجوی تصویری

جستجوی تصویری یک مدل بینایی متن‌باز (CLIP ViT-B/32، مجوز MIT) را روی سرور خود فروشگاه اجرا می‌کند؛ هیچ سرویس بیرونی به
کار نمی‌رود، پس در ایران هم کار می‌کند. فروشگاه مدل را هرگز خودش دانلود نمی‌کند: فایل را یک بار در `deploy/models` بگذارید
(فرمان‌ها و checksum SHA-256 در `deploy/models/README.md` است)، `IMAGE_SEARCH=true` را بگذارید و API را دوباره راه بیندازید
(`docker compose … up -d api`).

- **حافظه و پردازنده:** فایل حدود ۸۹ مگابایت است؛ API پس از نخستین جستجوی عکس حدود ۳۰۰ تا ۵۰۰ مگابایت حافظهٔ بیشتر
  می‌خواهد. هر عکس کسری از ثانیه وقت پردازنده می‌گیرد؛ حداکثر دو عکس با هم پردازش می‌شوند و هر بازدیدکننده در دقیقه ۱۰ عکس
  می‌تواند بفرستد (`RateLimiting__ImageSearchPermitPerWindow`).
- **عکس کالاها** در پس‌زمینه بردار می‌گیرند: پس از راه‌اندازی چند صد عکس در دقیقه، و بعد عکس‌های تازه در کمتر از یک دقیقه.
  گزارش API می‌نویسد «Made the image search vectors of N product images». فایل مدل تازه همه را دوباره می‌سازد.
- **خاموش یا بی فایل:** بی فایل، گزارش API می‌نویسد «Image search is off: no vision model at …» و دکمهٔ عکس
  نمایش داده نمی‌شود. چیز دیگری تغییر نمی‌کند.

### دستیار هوشمند

دستیار از روی داده‌های خود فروشگاه به مشتری پاسخ می‌دهد. یک مدل متن‌باز با Ollama روی سرور شما اجرا می‌شود؛ هیچ پرسشی از آن بیرون نمی‌رود، حساب یا کلیدی
لازم نیست و در ایران هم کار می‌کند. اجزا نرم‌افزار آزادند: عامل (Microsoft Agent Framework) و Ollama با مجوز MIT و مدل پیش‌فرض Qwen3.5 4B با مجوز
Apache 2.0.

۱. در `deploy/.env` مقدار `ASSISTANT_PROVIDER=Ollama` و `COMPOSE_PROFILES=assistant` را بگذارید (با کارت NVIDIA و NVIDIA Container Toolkit:
`assistant-gpu`) تا سرور مدل با هر راه‌اندازی بیاید.

۲. راه‌اندازی کنید و مدل را یک بار دریافت کنید (حدود ۳٫۳ گیگابایت؛ با کارت گرافیک نام سرویس `ollama-gpu` است):

<div dir="ltr">

```bash
docker compose -f deploy/docker-compose.yml --env-file deploy/.env up -d
docker compose -f deploy/docker-compose.yml --env-file deploy/.env exec ollama ollama pull qwen3.5:4b
```

</div>

۳. صفحهٔ **دستیار هوشمند** پنل وقتی مدل پاسخ دهد «آماده است» و وگرنه کمبود را می‌نویسد. پیش از مشتریان، خودتان به هر زبان فروشگاه چند پرسش بپرسید.

- **سخت‌افزار:** حدود ۵ گیگابایت حافظه افزون بر نیاز خود فروشگاه در نظر بگیرید. سنجش با مدل پیش‌فرض: با کارت NVIDIA RTX 3050 لپ‌تاپ (۴ گیگابایت از حافظهٔ کارت) هر پاسخ ۲ تا ۵ ثانیه؛ بی کارت، روی لپ‌تاپ Core i5 هشت‌هسته‌ای، حدود ۲۰ تا ۴۵ ثانیه (برآورد از سرعت خواندن و نوشتن آن). داشتن کارت گرافیک بسیار توصیه می‌شود. بارگذاری مدل پس از راه‌اندازی تا یک دقیقه طول می‌کشد و سپس در حافظه می‌ماند.
- **زبان‌ها:** به هر پنج زبان آزموده شد. فارسی، انگلیسی، آلمانی و عربی روان‌اند؛ پاسخ‌های ارمنی اطلاعات درست دارند ولی جمله‌هایشان گاهی ناشیانه است.
- **پرسش‌های هم‌زمان** در نوبت می‌مانند. `ASSISTANT_MAX_CONCURRENT=2` دوتا را با هم پاسخ می‌دهد و حافظهٔ بیشتری می‌خواهد.
- **سقف روزانه:** مشتری ۶۰، مهمان ۲۰ و کل فروشگاه ۲۰۰۰ پرسش؛ افزون بر آن ۸ در دقیقه و ۲۰۰ در روز برای هر حساب یا نشانی.
- **حریم خصوصی:** Ollama رمز عبور ندارد: پورت آن را هرگز منتشر نکنید. گفت‌وگوها پس از ۳۰ روز پاک می‌شوند.
- **reverse proxy شما** نباید پاسخ‌ها را نگه دارد (سرآیند `X-Accel-Buffering: no` فرستاده می‌شود و nginx آن را رعایت می‌کند).
- **سرور بی اینترنت:** مدل را روی رایانهٔ دیگری دریافت و پوشهٔ `models` آن را در volume به نام `ollama` (`/root/.ollama/models`) کپی کنید. مدل در پشتیبان‌ها نیست.
- **فروشگاه نمایشی** بی مدل، با یک متن آمادهٔ کوچک و محصولات و قیمت‌های واقعی فروشگاه پاسخ می‌دهد.

## ۴. چند فروشگاه روی یک سرور

به هر فروشگاه فایل env خودش را بدهید (مثلاً `shops/a.env`) با `COMPOSE_PROJECT_NAME`، `WEB_PORT` و `BACKUP_DIR`
جدا، و برای هر دامنه یک بلوک `server` در nginx. هرکدام را با
`docker compose -f deploy/docker-compose.yml --env-file shops/a.env up -d` راه بیندازید. همهٔ فروشگاه‌ها از همان
imageها استفاده می‌کنند و با `deploy/update.sh shops/a.env shops/b.env` با هم به‌روز می‌شوند (بخش ۶).

## ۵. پشتیبان‌گیری

کانتینر `backup` هر روز در `BACKUP_TIME` (به وقت UTC) یک مجموعهٔ پشتیبان می‌سازد، هرکدام را با بازیابی در یک
پایگاه دادهٔ موقت می‌آزماید، و `BACKUP_KEEP_DAYS` روز نگه می‌دارد (هرگز کمتر از سه مجموعهٔ آخر). هر مجموعه پوشه‌ای در
`BACKUP_DIR` است (پیش‌فرض `deploy/backups/`) با پایگاه داده، فایل‌های بارگذاری‌شده، خلاصه و checksum. جزئیات:
[deploy/README.md](../../deploy/README.md#backups).

آنچه خودتان باید انجام دهید:

۱. **مجموعه‌ها را هر روز به بیرون از سرور کپی کنید:** با rsync، rclone یا سرویس پشتیبان میزبان. در مجموعه‌ها دادهٔ
شخصی مشتریان هست: نسخه‌ها را رمزنگاری کنید (مثلاً `rclone crypt` یا `restic`) و دسترسی به آن‌ها را محدود کنید.

۲. **`deploy/.env` را** (و پیکربندی nginx را) جای امنی نگه دارید: در مجموعه‌ها نیستند.

۳. **سلامت پشتیبان را پایش کنید** (بخش ۷) و چند بار در سال، بازیابی کامل را روی یک سرور یدکی تمرین کنید.

<div dir="ltr">

```bash
bash deploy/restore.sh --list                         # the sets, newest first
bash deploy/restore.sh 20261217-013000-scheduled      # asks for the name again, then restores
```

</div>

انتقال به سرور تازه: مثل بخش ۲ با همان `.env` قدیمی نصب کنید، یک مجموعه را در `BACKUP_DIR` کپی کنید، مجموعهٔ
کانتینرها را راه بیندازید و `deploy/restore.sh` را با آن مجموعه اجرا کنید.

## ۶. به‌روزرسانی

<div dir="ltr">

```bash
cd /opt/onlineshop && git pull                         # the scripts and compose file of the new version
# set IMAGE_TAG in deploy/.env to the new version, then:
bash deploy/update.sh                                  # or: bash deploy/update.sh --build (build here)
```

</div>

`update.sh` نخست یک مجموعهٔ پشتیبان آزموده با نام `…-pre-update` می‌سازد (imageهای در حال اجرا را هم ثبت می‌کند)،
سپس imageهای تازه را می‌گیرد یا می‌سازد، مجموعه را دوباره راه می‌اندازد (API هنگام شروع پایگاه داده را به‌روز
می‌کند) و صبر می‌کند تا API آماده شود. اگر گامی شکست بخورد، کار را متوقف می‌کند و فرمان دقیق `deploy/restore.sh` را
چاپ می‌کند که فروشگاه را با imageهای قدیمی به حالت پیش از به‌روزرسانی برمی‌گرداند. با چند فروشگاه، آن‌ها را به نوبت
به‌روز می‌کند و در نخستین شکست می‌ایستد.

مرتب به‌روزرسانی کنید: اصلاح‌های امنیتی فقط با به‌روزرسانی به شما می‌رسند. هر نسخه و آنچه از شما می‌خواهد (تغییری در
`.env` یا یک کار دستی) در [CHANGELOG.md](../../CHANGELOG.md) آمده است (انگلیسی): پیش از بالا بردن `IMAGE_TAG` آن را
بخوانید. نسخه‌های اصلاحی و فرعی (1.0.1، 1.1.0) هرگز چنین کاری نمی‌خواهند.

## ۷. پایش

| چه چیزی | چگونه | حالت سالم |
|---|---|---|
| کانتینرها | `docker compose ... ps` | همه `running`؛ `web` و `backup` در حالت `healthy` |
| دسترس‌پذیری فروشگاه | یک سرویس پایش بیرونی روی `https://<دامنه>/robots.txt` | HTTP 200 |
| API و پایگاه داده | `docker compose ... exec web wget -qO- http://api:8080/health/ready` | `Healthy` |
| پشتیبان | سلامت کانتینر `backup` | `unhealthy` یعنی ۲۶ ساعت پشتیبان موفقی نبوده: `docker compose ... logs backup` |
| خطاها | `docker compose ... logs --since 1h api` | هیچ خطی با سطح `ERR` یا `FTL` |
| حمله به ورود | هشدارهای «Sign-in failed»، «Sign-in refused»، «Second sign-in step failed» و «burned after too many wrong attempts» در `logs api` | چند مورد در روز |
| کندی پایگاه داده | هشدارهای «Slow database command» (بیش از ۵۰۰ میلی‌ثانیه) در `logs api` | به‌ندرت |
| دیسک | `df -h` و `docker system df` | جا برای دو برابر شدن پایگاه داده و برای پشتیبان‌ها |
| گواهی TLS | زمان‌بند certbot آن را تمدید می‌کند؛ سرویس پایش ۱۴ روز پیش از انقضا هشدار دهد | |

گزارش‌ها (log) در Docker نگه داشته می‌شوند؛ هر کانتینر حداکثر ۵ فایل ۱۰ مگابایتی. برای نگه‌داری طولانی‌تر آن‌ها را به
سامانهٔ گزارش خود بفرستید (log driver از نوع journald یا syslog، Loki و …). در گزارش‌ها هرگز رمز عبور، شمارهٔ کارت یا
کد دیده نمی‌شود؛ رویدادهای ورود فقط شناسهٔ کاربر را دارند.

فرمان‌های پرکاربرد:

<div dir="ltr">

```bash
docker compose -f deploy/docker-compose.yml --env-file deploy/.env logs -f api      # follow the API log
docker compose -f deploy/docker-compose.yml --env-file deploy/.env restart api web  # restart without data loss
docker compose -f deploy/docker-compose.yml --env-file deploy/.env exec db psql -U onlineshop onlineshop
```

</div>

## ۸. فهرست وارسی امنیت

- `SITE_URL` با `https://` است، `SEO_ALLOW_INDEXING=true` فقط روی فروشگاه واقعی، و `AUTH_SECURE_COOKIES=true`.
- دسترسی `deploy/.env` برابر 600 است؛ `POSTGRES_PASSWORD`، `ADMIN_PASSWORD` و `REVALIDATE_SECRET` مقدارهای تصادفی
  بلندند؛ رمز عبور نخستین مدیر پس از نخستین ورود عوض شده است.
- فقط 80/443 (و SSH) باز است؛ `WEB_BIND` همان `127.0.0.1` می‌ماند؛ پورت پایگاه داده و جستجو هرگز منتشر نمی‌شود.
- کارکنان با ورود دومرحله‌ای وارد می‌شوند (`REQUIRE_STAFF_TWO_FACTOR=true`).
- پشتیبان‌ها رمزنگاری‌شده به بیرون از سرور کپی می‌شوند.
- بسته‌های سرور و خود فروشگاه مرتب به‌روز می‌شوند.

بیشتر: [docs/SECURITY.md](../SECURITY.md) (فهرست OWASP Top 10 کد).

## ۹. سرور ویندوز

imageها لینوکسی‌اند. روی ویندوز:

- **ویندوز ۱۰/۱۱ یا سروری با Docker Desktop** (با WSL 2): همهٔ موارد بالا همین‌طور کار می‌کند؛ `docker compose` در
  PowerShell، و `deploy/update.sh` و `deploy/restore.sh` در Git Bash یا WSL. برای reverse proxy با TLS از IIS (URL
  Rewrite و Application Request Routing) یا nginx ویندوز به `127.0.0.1:3000` استفاده کنید. شرایط مجوز Docker Desktop
  را برای اندازهٔ شرکت خود بررسی کنید.
- **Windows Server بدون Docker Desktop:** یک ماشین مجازی کوچک لینوکس (Hyper-V) با Docker اجرا کنید، یا بدون Docker
  نصب کنید (بخش ۱۰).

## ۱۰. بدون Docker (پیشرفته)

بخش‌ها مستقیم روی سرور هم اجرا می‌شوند: PostgreSQL 18، runtime نسخهٔ ۱۰ ASP.NET Core و Node.js 26 LTS.

۱. **پایگاه داده:** یک login و یک پایگاه دادهٔ خالی متعلق به آن بسازید (`CREATE ROLE onlineshop LOGIN PASSWORD '…';
CREATE DATABASE onlineshop OWNER onlineshop;`). API جدول‌ها و افزونهٔ `pg_trgm` را خودش می‌سازد.

۲. **API:** `dotnet publish src/OnlineShop.Api -c Release -o /opt/onlineshop/api -p:OpenApiGenerateDocuments=false`.
در آن پوشه `dotnet OnlineShop.Api.dll` را با متغیرهای محیطی سرویس `api` در
[docker-compose.yml](../../deploy/docker-compose.yml) اجرا کنید (همان نام‌ها، مثلاً `Store__PublicUrl`)، به‌علاوهٔ
`ASPNETCORE_ENVIRONMENT=Production`، `ASPNETCORE_URLS=http://127.0.0.1:5000`،
`ConnectionStrings__Default=Host=localhost;Database=onlineshop;Username=onlineshop;Password=…` و
`Database__MigrateOnStartup=true`. فایل‌های بارگذاری‌شده در `App_Data/media` همان پوشه می‌روند (`Storage__LocalPath`
جایشان را عوض می‌کند).

۳. **وب:** در `apps/web`: `npm ci && npm run build`؛ سپس `.next/standalone/` را به `/opt/onlineshop/web`،
`.next/static/` را به `/opt/onlineshop/web/.next/static/` و `public/` را به `/opt/onlineshop/web/public/` کپی کنید.
آنجا `node server.js` را با `NODE_ENV=production`، `PORT=3000`، `HOSTNAME=127.0.0.1`،
`API_INTERNAL_URL=http://127.0.0.1:5000`، `SITE_URL`، `SEO_ALLOW_INDEXING` و `REVALIDATE_SECRET` اجرا کنید.

۴. **سرویس‌ها:** هر دو را به‌صورت سرویسی اجرا کنید که پس از خطا دوباره راه بیفتد (روی لینوکس واحد systemd؛ روی
ویندوز یک service wrapper یا Task Scheduler با «at startup»)، API را اول راه بیندازید و reverse proxy را جلوی پورت
3000 بگذارید.

۵. **پشتیبان:** اسکریپت‌های `deploy/backup/` روی خود سرور هم اجرا می‌شوند (POSIX sh، ابزار کلاینت PostgreSQL 18 و
tar)، مثلاً از cron در ساعت 01:30:

<div dir="ltr">

```bash
PGHOST=localhost PGUSER=onlineshop PGDATABASE=onlineshop BACKUP_DIR=/var/backups/onlineshop \
  MEDIA_DIR=/opt/onlineshop/api/App_Data/media sh /opt/onlineshop/src/deploy/backup/backup.sh scheduled
```

</div>

(رمز عبور در `~/.pgpass`). بازیابی با `restore.sh --replace <set>`، پس از توقف هر دو سرویس.

۶. **به‌روزرسانی:** پشتیبان بگیرید، سرویس‌ها را متوقف کنید، هر دو پوشه را با ساخت تازه جایگزین کنید و راه بیندازید؛
API هنگام شروع پایگاه داده را به‌روز می‌کند.

## ۱۱. SQL Server، MySQL و موتور جستجوی بیرونی

API روی SQL Server 2019 به بالا یا MySQL 8.4 به بالا هم اجرا می‌شود و برای کاتالوگ بزرگ می‌تواند از OpenSearch یا
Elasticsearch استفاده کند. هر دو در
[deploy/README.md](../../deploy/README.md#sql-server-or-mysql-instead-of-postgresql-optional) آمده‌اند. سرویس `backup`
فقط برای PostgreSQL است؛ از آن پایگاه‌های داده با ابزار خودشان، همراه فایل‌ها، پشتیبان بگیرید.

## ۱۲. میزبانی در ایران

- در ایران میزبانی کنید: درگاه‌های ایرانی فقط سرور ایرانی را می‌پذیرند و سرویس‌های بین‌المللی ممکن است مسدود باشند.
- imageها را از رجیستری‌ای بگیرید که از ایران در دسترس است (`REGISTRY`؛ برای `POSTGRES_IMAGE` هم همین‌طور) یا روی
  خود سرور بسازید. به‌جای
  Elasticsearch از OpenSearch استفاده کنید.
- ورود با حساب‌های دیگر و Web Push را خاموش بگذارید (به سرویس‌های بیرون از کشور وابسته‌اند). پیامک: کاوه‌نگار یا
  SMS.ir.
- فروشگاه هیچ فونت، اسکریپت یا تصویری از سرویس بیرونی بارگذاری نمی‌کند، پس با قطع اینترنت بین‌الملل هم صفحه‌ها کار
  می‌کنند.

## ۱۳. رفع اشکال

| نشانه | کجا را ببینید |
|---|---|
| API مدام دوباره راه می‌افتد | `logs api`: معمولاً مقداری جاافتاده یا نادرست؛ پیام نام تنظیم را می‌گوید. |
| «Cross-site request rejected» (`security.origin_rejected`) هنگام ذخیره یا ورود | `SITE_URL` با نشانی مرورگر فرق دارد (http/https، `www` یا پورت). |
| پس از هر درخواست از حساب خارج می‌شوید | `AUTH_SECURE_COOKIES=true` روی نسخهٔ آزمایشی بدون HTTPS: HTTPS بگذارید یا آنجا `false` کنید. |
| ایمیلی نمی‌رسد | خطاهای SMTP در `logs api`؛ [ارسال ایمیل](email.fa.md). |
| بارگذاری با خطای 413 | سقف اندازهٔ درخواست در proxy (`client_max_body_size 52m` در nginx). |
| پرداخت‌ها «در انتظار» می‌مانند | نشانی و کلید webhook درگاه (Stripe/PayPal)؛ IP سرور ثبت‌شده نزد بانک (ایران). |
| `backup` ناسالم است | `logs backup`؛ فضای دیسک؛ رمز عبور پایگاه داده. |

</div>
