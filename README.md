# پشتیبان‌بان دیتابیس

ابزار پشتیبان‌گیری MySQL با endpoint امن PHP روی هاست و کلاینت Windows. کلاینت dump فشرده را دانلود می‌کند، اندازه و SHA-256 و سلامت gzip را بررسی می‌کند و پس از ذخیرهٔ موفق، فایل موقت هاست را حذف می‌کند. نام نسخه‌ها تاریخ شمسی دارد و برای هر دیتابیس سه نسخهٔ محلی نگه داشته می‌شود.

## امکانات

- احراز هویت API با Bearer token و ارتباط HTTPS
- ساخت فایل SQL فشرده با `mysqldump`
- کنترل یکپارچگی دانلود پیش از حذف فایل موقت هاست
- برنامهٔ Windows گرافیکی فارسی و راست‌به‌چپ برای ویرایش دیتابیس‌ها و دیدن تاریخچه
- ساخت توکن تصادفی امن و کپی آن از رابط گرافیکی
- زمان‌بندی روزانه یا هفتگی با Windows Task Scheduler
- ثبت خطاها و اجرای زمان‌بندی‌شده در `backup-manager.log`

## محتویات

- `on-host/backup.php`: endpoint هاست
- `on-host/.env.example`: قالب تنظیمات هاست
- `on-local/main.go`: کلاینت خط فرمان
- `on-local/manager/`: سورس رابط گرافیکی Windows
- `on-local/config.example.json`: نمونه تنظیمات کلاینت
- `GUIDE.md`: راهنمای کامل نصب و استفاده به فارسی

## راه‌اندازی هاست

1. `backup.php`، `.env.example` (با نام `.env`) و فایل deny وب‌سرور را کنار هم قرار دهید.
2. در `.env` مقدار تصادفی `BACKUP_API_TOKEN` و مسیر مطلق یک پوشهٔ خصوصی و قابل‌نوشتن در `BACKUP_STORAGE_DIR` را تنظیم کنید.
3. پوشهٔ ذخیره‌سازی را بیرون از web root بسازید. برای Nginx دسترسی مستقیم به `/.env` را در تنظیمات سایت مسدود کنید.
4. HTTPS، PHP 8+، zlib، `proc_open` و `mysqldump` لازم هستند.

جزئیات و عیب‌یابی در [راهنمای فارسی](GUIDE.md) و [راهنمای هاست](on-host/README.md) آمده است.

## تنظیم کلاینت

از `on-local/config.example.json` یک کپی با نام `config.json` بسازید و برای هر دیتابیس نام، میزبان، نام کاربری، گذرواژه، URL پایهٔ endpoint و توکن را وارد کنید. URL باید HTTPS باشد و به پوشهٔ حاوی `backup.php` اشاره کند.

در ویندوز، `BackupManager.exe`، `backup-client.exe` و `config.json` را در یک پوشه قرار دهید و برنامهٔ گرافیکی را اجرا کنید. برای زمان‌بندی خودکار، رایانه باید روشن باشد و حساب ویندوز وارد سیستم شده باشد.

## ساخت از سورس

```powershell
cd on-local
go build -trimpath -ldflags="-s -w" -o backup-client.exe .
dotnet publish .\manager\BackupManager.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o .\dist
```

فایل‌های محلی `.env` و `config.json`، لاگ‌ها و خروجی build در Git نادیده گرفته می‌شوند. هیچ‌وقت فایل تنظیمات واقعی را در issue یا release قرار ندهید.
