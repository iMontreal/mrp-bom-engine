# mrp-bom-engine

C# (.NET 10) ile geliştirilmiş çok seviyeli ürün ağacı (BOM) patlatma, zaman fazlı MRP net ihtiyaç planlama, FEFO/FIFO lot tahsisi ve geri çağırma izlenebilirlik motoru.

## Projeler

- `src/MrpBom.Core`: Çizge döngü kontrolü (`BomExploder`), emniyet stoğu + MOQ/katsayı yuvarlamalı MRP planlayıcı (`MrpScheduler`), FEFO/FIFO lot tahsis ve geriye/ileriye dönük lot izleme (`LotTraceabilityGraph`).
- `src/MrpBom.Cli`: Örnek çok seviyeli pompa üretim senaryosu çalıştıran konsol uygulaması.
- `tests/MrpBom.Tests`: Döngüsel BOM yol tespiti, ortak bileşenli (diamond) ağaç fire hesabı, termin/tedarik kesişimi ve lot geri çağırma testleri.

## Özellikler

- Üç renkli DFS ile döngüsel ürün ağacı kontrolü (döngü yolunu SKU sırasıyla raporlar).
- Topolojik sıra ile çok seviyeli MRP: üst montaj emirlerinden gelen bileşen taleplerini `DueDate - LeadTimeDays` tarihine göre kaydırır, ortak alt bileşen taleplerini tek havuzda toplar.
- Minimum sipariş miktarı (MOQ), katlı sipariş yuvarlama ve emniyet stoğu hesabı; beklenen satınalma girişlerinin yalnızca termin tarihine yetişenlerini kullanılabilir sayar.
- Son kullanma tarihi geçmiş lotları dışlayan FEFO tahsisi ve iş emri tüketimlerinden ileri/geri geri çağırma grafiği.

## Çalıştırma ve testler

```powershell
dotnet test MrpBomEngine.sln -c Release
```

Örnek MRP planını çalıştırmak için:

```powershell
dotnet run --project src/MrpBom.Cli/MrpBom.Cli.csproj
```
