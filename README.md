# mrp-bom-engine

C# (.NET 10) ile geliştirilmiş çok seviyeli ürün ağacı (BOM) patlatma, zaman fazlı MRP net ihtiyaç planlama, FEFO/FIFO lot tahsisi, geri çağırma izlenebilirlik motoru ve etkileşimli web stüdyosu.

![MRP ve Ürün Ağacı Stüdyosu](docs/studio-mrp.png)

## Projeler

- `src/MrpBom.Core`: Çizge döngü kontrolü (`BomExploder`), emniyet stoğu + MOQ/katsayı yuvarlamalı MRP planlayıcı (`MrpScheduler`), FEFO/FIFO lot tahsis ve geriye/ileriye dönük lot izleme (`LotTraceabilityGraph`).
- `src/MrpBom.Studio`: Tarayıcıda çalışan etkileşimli BOM/MRP planlama ve geri çağırma paneli (`http://127.0.0.1:5143`). Fire oranlarını, sipariş terminini ve tedarik tarihini değiştirip canlı MRP emirlerini görmeyi, döngüsel BOM hatasını tetiklemeyi ve FEFO/recall simülasyonunu sağlar.
- `src/MrpBom.Cli`: Örnek çok seviyeli pompa üretim senaryosunu konsola basan araç.
- `tests/MrpBom.Tests`: Döngüsel BOM yol tespiti, ortak bileşenli (diamond) ağaç fire hesabı, termin/tedarik kesişimi, lot geri çağırma ve stüdyo API testleri (`7` test).

## Çalıştırma ve testler

Tarayıcıda etkileşimli stüdyoyu açmak için `Start-Studio.bat` dosyasını veya şu komutu çalıştırın:

```powershell
dotnet run --project src/MrpBom.Studio/MrpBom.Studio.csproj -c Release
```

Tüm testleri çalıştırmak için:

```powershell
dotnet test MrpBomEngine.sln -c Release
```

Konsol demosunu çalıştırmak için:

```powershell
dotnet run --project src/MrpBom.Cli/MrpBom.Cli.csproj
```
