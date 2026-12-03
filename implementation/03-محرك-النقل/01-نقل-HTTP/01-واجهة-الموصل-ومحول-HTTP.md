# P3-S1-T1 واجهة الموصّل ومحول HTTP

- **المرحلة:** 03 محرك النقل
- **القصة:** نقل HTTP باتصال واحد
- **اللغة:** C# / .NET 10، إلا إذا ذكر التاسك ملفاً تحت `extensions/` فيكون TypeScript
- **يعتمد على:** P2-S1-T2

## المطلوب

عزل HTTP خلف واجهة حتى يضاف FTP لاحقاً من دون لمس العامل.

## الملفات المتوقعة

- `src/Idm.Engine/Protocols/IProtocolClient.cs`
- `src/Idm.Engine/Protocols/HttpRangeClient.cs`
- `src/Idm.Engine/Protocols/MmsProtocolClient.cs`

## خطوات التنفيذ

1. عرّف عملية قراءة نطاق: العنوان، والبداية، والنهاية الاختيارية، وإلغاء، ودفق.
2. `HttpRangeClient` يرسل `Range` ويطلب 206. الاستجابة 200 مقبولة فقط إذا كانت البداية صفراً.
3. `MmsProtocolClient` يرمي `ProtocolNotSupportedException` برسالة تصلح للعرض. لا محاولة اتصال.
4. استخدم `SocketsHttpHandler` مع إبقاء الاتصال حياً. لا تنشئ `HttpClient` لكل نطاق.

## معايير القبول

- [ ] اختبار على `HttpListener` محلي يعيد 206 ويطابق البايتات.
- [ ] طلب استئناف يعامله خادم الاختبار كـ 200 مع بداية أكبر من صفر فيُرفض.
- [ ] نداء MMS لا يفتح مقبساً.
