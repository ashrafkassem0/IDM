# P5-S1-T1 هيكل MVVM

- **المرحلة:** 05 واجهة سطح المكتب
- **القصة:** النافذة الرئيسية
- **اللغة:** C# / .NET 10، إلا إذا ذكر التاسك ملفاً تحت `extensions/` فيكون TypeScript
- **يعتمد على:** P3-S4-T3

## المطلوب

ربط النافذة بنماذج عرض عبر CommunityToolkit.Mvvm.

## الملفات المتوقعة

- `src/Idm.App/ViewModels/MainViewModel.cs`
- `src/Idm.App/MainWindow.xaml`

## خطوات التنفيذ

1. أضف حزمة CommunityToolkit.Mvvm لمشروع App فقط.
2. النموذج يحمّل المهام عبر حالات Application، ولا ينشئ `HttpClient`.
3. التقدم يصل من `IProgress` مجدول على مزامن WPF حتى لا يلمس العامل عناصر الواجهة.

## معايير القبول

- [ ] النافذة تفتح وتغلق مع قاعدة اختبار مؤقتة من دون تنزيل حقيقي.
- [ ] لا استخدام لـ `HttpClient` داخل مجلد ViewModels.
