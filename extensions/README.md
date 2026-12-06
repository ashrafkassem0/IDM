# تثبيت الإضافة للتطوير

هذه الخطوات لتحميل الإضافة مؤقتاً وتسجيل مضيف الرسائل المحلية على ويندوز. التسجيل يدوي على مسار البناء المحلي، بلا مثبّت.

Safari ليس ضمن هذه النسخة.

الأوامر من جذر المستودع، إلا بناء الإضافة فهو من `extensions\chromium`.

## بناء المضيف

```text
dotnet build src/Idm.sln
```

`src\Idm.Host\Idm.Host.csproj` يستهدف `net10.0-windows`، وينسخ `com.idm.host.json` إلى مجلد الإخراج بجانب المنفّذ. البناء الافتراضي (Debug) يكتب الملفين:

- `src\Idm.Host\bin\Debug\net10.0-windows\Idm.Host.exe`
- `src\Idm.Host\bin\Debug\net10.0-windows\com.idm.host.json`

البناء بـ `-c Release` يضع الملفين تحت `src\Idm.Host\bin\Release\net10.0-windows\`.

اسم المضيف في ملف البيان وفي الإضافة هو `com.idm.host`. حقل `path` قيمته `Idm.Host.exe`. على ويندوز يُفتح هذا الاسم من المجلد الذي يحتوي ملف البيان، فيجد `Idm.Host.exe` بجانبه في مجلد الإخراج.

قيمة السجل هي المسار المطلق لنسخة الإخراج `src\Idm.Host\bin\Debug\net10.0-windows\com.idm.host.json`. ملف المصدر `src\Idm.Host\com.idm.host.json` هو الذي ينسخه البناء إلى ذلك المجلد.

## بناء الإضافة

من `extensions\chromium`:

```text
npm install
npm run build
```

`npm run build` يشغّل `extensions\shared\scripts\build.mjs`. السكربت يملأ مجلدي التحميل:

- `extensions\chromium` وفيه `manifest.json`، لـ Chrome وEdge وOpera
- `extensions\firefox` وفيه `manifest.json`، لـ Firefox، ومعرّف الإضافة `idm@idm.local`

المجلد القابل للتحميل هو المجلد الذي يحتوي `manifest.json`.

## التحميل المؤقت

Chrome وEdge وOpera يحمّلون المجلد `extensions\chromium`.

- Chrome: افتح `chrome://extensions`، فعّل Developer mode، ثم Load unpacked، واختر `extensions\chromium`.
- Edge: افتح `edge://extensions`، فعّل Developer mode، ثم Load unpacked، واختر المجلد نفسه.
- Opera: افتح `opera://extensions`، فعّل Developer mode، ثم Load unpacked، واختر المجلد نفسه.

بعد التحميل تعرض صفحة الإضافات معرّف الإضافة. هذا المعرّف يُكتب في `allowed_origins` كما في القسم التالي.

Firefox: افتح `about:debugging#/runtime/this-firefox`، ثم Load Temporary Add-on، واختر الملف `extensions\firefox\manifest.json`. معرّف الإضافة في البيان هو `idm@idm.local`. التحميل المؤقت في Firefox يزول عند إغلاق المتصفح، ويُعاد من الصفحة نفسها بعد فتحه.

## تسجيل المضيف على ويندوز

اسم المفتاح هو `com.idm.host`. قيمته الافتراضية من النوع REG_SZ هي المسار المطلق لملف البيان في مجلد الإخراج.

قبل التسجيل، عدّل نسخة الإخراج `src\Idm.Host\bin\Debug\net10.0-windows\com.idm.host.json`:

- في `allowed_origins` ضع `chrome-extension://` ثم معرّف الإضافة الظاهر بعد التحميل ثم `/`.
- أضف `allowed_extensions` بالقيمة `idm@idm.local` حتى يربط Firefox المضيف نفسه.
- أبقِ `name` على `com.idm.host`، و`type` على `stdio`، و`path` على `Idm.Host.exe`.

إذا أعدت `dotnet build` وكان ملف المصدر أحدث، يستبدل البناء نسخة الإخراج بنسخة المصدر. أعد وضع المعرّف في نسخة الإخراج بعد ذلك.

من جذر المستودع، بعد وجود الملف:

```powershell
$manifest = (Resolve-Path "src\Idm.Host\bin\Debug\net10.0-windows\com.idm.host.json").Path

reg add "HKCU\Software\Google\Chrome\NativeMessagingHosts\com.idm.host" /ve /t REG_SZ /d "$manifest" /f
reg add "HKCU\Software\Microsoft\Edge\NativeMessagingHosts\com.idm.host" /ve /t REG_SZ /d "$manifest" /f
reg add "HKCU\Software\Opera Software\Opera Stable\NativeMessagingHosts\com.idm.host" /ve /t REG_SZ /d "$manifest" /f
reg add "HKCU\Software\Mozilla\NativeMessagingHosts\com.idm.host" /ve /t REG_SZ /d "$manifest" /f
```

المفاتيح للمستخدم الحالي:

| المتصفح | مفتاح السجل |
| --- | --- |
| Chrome | `HKCU\Software\Google\Chrome\NativeMessagingHosts\com.idm.host` |
| Edge | `HKCU\Software\Microsoft\Edge\NativeMessagingHosts\com.idm.host` |
| Opera | `HKCU\Software\Opera Software\Opera Stable\NativeMessagingHosts\com.idm.host` |
| Firefox | `HKCU\Software\Mozilla\NativeMessagingHosts\com.idm.host` |

Opera يقرأ أيضاً مفتاح Chrome `HKCU\Software\Google\Chrome\NativeMessagingHosts\com.idm.host`. أمر Chrome يغطي هذا المسار، وأمر Opera Stable يسجّل مفتاح أوبرا.

مع Release استبدل `bin\Debug` بـ `bin\Release` في `Resolve-Path`.

المتصفح يشغّل `Idm.Host.exe` حين ترسل الإضافة رسالة إلى `com.idm.host`.

## إعادة تشغيل المتصفح

تغيير الدمج يتطلب إعادة تشغيل المتصفح. بعد إنشاء مفاتيح السجل، أو تعديل `com.idm.host.json`، أو تغيير الأصل المسموح، أغلق Chrome وEdge وOpera وFirefox بالكامل ثم افتح المتصفح من جديد. في Firefox أعد تحميل الإضافة المؤقتة من `about:debugging` بعد الفتح.
