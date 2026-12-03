# حل Internet Download Manager

البناء والاختبارات يُشغَّلان من جذر المستودع.

## البناء

```text
dotnet build src/Idm.sln
```

## الاختبارات

```text
dotnet test src/Idm.sln
```

الأمر يبني الحل ثم يشغّل مشاريع الاختبار: `Idm.Domain.Tests` و`Idm.Application.Tests` و`Idm.Engine.Tests` و`Idm.Infrastructure.Tests` و`Idm.Cli.Tests`.

مشاريع الاختبار على `net10.0`. الاستثناء هو `Idm.Cli.Tests` على `net10.0-windows`، لأن `Idm.Cli` يستهدف `net10.0-windows` ولا يمكن لمشروع `net10.0` أن يرجع إليه.

## إضافة المتصفح

إضافة المتصفح (TypeScript) ستعيش لاحقاً في المسار `extensions/` خارج مشاريع C#. هذا المجلد غير موجود بعد، ولا يُنشأ مع هيكل الحل الحالي.
