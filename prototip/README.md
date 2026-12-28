# Pamja e re e Tide (prototip)

Këtu mund të shohësh dhe të provosh si do të duket Tide. Të dhënat janë shembull: prototipi nuk lexon arkivin, nuk regjistron ekranin dhe nuk dërgon asgjë në internet. E njëjta pamje është tani edhe te Tide i vërtetë, me të dhënat e tua: shih [si ta nisësh](#si-të-nisësh-edhe-pjesët-e-vërteta).

## Si ta marrësh dhe ta hapësh

```powershell
git clone https://github.com/xhoanagjoshi1-tech/Tide.git   # vetëm herën e parë
cd Tide
git fetch origin
git switch pamja
start prototip/index.html
```

Nuk ka nevojë për instalim. Në Mac, rreshti i fundit është `open prototip/index.html`.

## Si ta vësh në internet

Ngarko dosjen `prototip` te çdo shërbim për faqe statike. Nuk ka asgjë për të ndërtuar dhe faqja kryesore është `index.html`. Lëri skedarët bashkë, sepse faqja merr shkronjat nga `young-serif.woff2`.

Kodi i hyrjes është vetëm pjesë e pamjes: pranon çdo 4 shenja dhe nuk e mbron faqen.

## Çfarë të provosh

| Veprimi | Çfarë ndodh |
| --- | --- |
| Shkruaj 4 shenja dhe shtyp **Hyr** | Kodi fluturon te dielli dhe ngjitesh në sipërfaqe |
| **Detyrë e re** | Letra paloset, bëhet varkë dhe bie në det |
| Kliko një varkë | Detyra kryhet dhe varka largohet. **Ktheje** e sjell prapa |
| Kliko mbi valë | Hapet koha e ditës sipas programeve |
| **Zhytu në kujtesë** | Zbret te kujtimet. Sa më thellë, aq më të vjetra |
| Kliko një flluskë | Hapet kujtimi. Mund ta kopjosh ose ta fshish |
| Kërko `plazhi` | Drita kalon nëpër det dhe gjetjet dalin në sipërfaqe |
| Ikona e diellit lart djathtas | Ngjitesh te cilësimet |
| **Provo orën** poshtë majtas | Qielli ndryshon nga mëngjesi në natë |

Te cilësimet ndizen tingujt e ujit dhe fiken animacionet. Nëse sistemi yt kërkon më pak lëvizje, prototipi hapet me animacionet e fikura.

## Si ta ndryshosh

Gjithçka është te `index.html`: stilet, teksti, të dhënat shembull (`MEM`) dhe ngjyrat e programeve (`COLOR`). Ruaje dhe rifresko faqen.

## Si të nisësh edhe pjesët e vërteta

Duhet [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0). Komandat jepen nga dosja kryesore e projektit.

**Programi Tide në Windows**, me arkiv prove të ndarë:

```powershell
$env:TIDE_DATA_DIR = "$env:TEMP\tide-prove"
dotnet run --project backend/Tide.csproj -- desktop
```

Paneli hapet vetë, pa kod. Regjistrimi fillon në pauzë, derisa të zgjedhësh programet te cilësimet dhe të shtypësh **Nis regjistrimin**. Mos e hiq rreshtin e parë nëse ke tashmë një arkiv Tide: ky version e kalon arkivin në një format që versionet e vjetra nuk e lexojnë. Për Mac shih [README kryesor](../README.md).

**Portali i llogarive:**

```powershell
dotnet run --project src/Tide.Cloud --launch-profile http
```

Hapet te `http://localhost:5170`. Emaili i konfirmimit nuk dërgohet, por shfaqet në terminal. Për ta vënë portalin në internet duhen ende një server emaili (`Mail:Smtp`), një projekt Google Cloud (`Google:ClientId`, `Google:ClientSecret`) dhe çelësat e Paddle.

## Çfarë mungon

- Provat në Firefox, Safari, Mac dhe telefon. Deri tani pamja është provuar vetëm në Edge, në Windows.

Shkronjat janë Young Serif, me licencën te `OFL-YoungSerif.txt`.
