# Meertaligheid — todo

## Huidige stand

- Alle tekst staat in de code als `AppLocalization.T("Nederlands", "English")` of `TF(...)` met `{0}`: 315 aanroepen, 253 unieke zinnen.
- Andere talen: `DropUninstaller/Languages/<code>.json`, ingebouwd in de exe. Een taal verschijnt in Instellingen zodra zijn bestand er is.
- Alle 26 talen van fase 1 hebben een volledig bestand (24 vertaalbestanden + nl/en in de code).
- Nieuwe tekst in de code? Daarna `dotnet run --project tools/LocalizationCheck` draaien: toont per taal wat mist.
- Installer (Inno Setup) heeft alleen Nederlands + Engels, met een paar hard-gecodeerde Nederlandse taken.
- Over-pagina: intro-tekst komt van GitHub (`about-intro.txt`) — die is in één taal.

## Aanpak

Niet alle 305 aanroepen omschrijven naar sleutels. In plaats daarvan:

- De **Engelse zin is de sleutel**. `T(nl, en)` blijft zoals het is; voor elke andere taal zoekt het de Engelse zin op in een vertaalbestand en valt terug op Engels als er geen vertaling is. Zo kan geen enkele tekst ooit leeg worden.
- Per taal één **JSON-bestand** (`Languages/de.json`: `{ "Delete selected": "Ausgewählte löschen", ... }`), ingebouwd in de exe. Makkelijk te verbeteren door anderen via GitHub, zonder C# te kennen.
- Geïnterpoleerde teksten worden `T(nl, en, args)` met `{0}`, `{1}` — de waarden worden pas na het vertalen ingevuld.
- Een **controle-script** dat alle Engelse zinnen uit de code haalt en per taal meldt wat ontbreekt of overbodig is. Draait vóór elke release, zodat nieuwe teksten niet stilletjes onvertaald blijven.

## Voorgestelde talen

Fase 1 — 26 talen (links-naar-rechts, geen speciale opmaak nodig):

| # | Taal | Code | Opmerking |
|---|------|------|-----------|
| 1 | English | en | bestaat al |
| 2 | Nederlands | nl | bestaat al |
| 3 | Deutsch | de | |
| 4 | Français | fr | |
| 5 | Español | es | |
| 6 | Italiano | it | |
| 7 | Português (Brasil) | pt-BR | |
| 8 | Português (Portugal) | pt-PT | |
| 9 | Polski | pl | |
| 10 | Čeština | cs | |
| 11 | Magyar | hu | |
| 12 | Română | ro | |
| 13 | Svenska | sv | |
| 14 | Dansk | da | |
| 15 | Norsk bokmål | nb | |
| 16 | Suomi | fi | lange woorden — lay-out checken |
| 17 | Ελληνικά | el | |
| 18 | Türkçe | tr | |
| 19 | Русский | ru | |
| 20 | Українська | uk | |
| 21 | 日本語 | ja | |
| 22 | 한국어 | ko | |
| 23 | 简体中文 | zh-Hans | |
| 24 | 繁體中文 | zh-Hant | |
| 25 | Bahasa Indonesia | id | |
| 26 | Tiếng Việt | vi | |

Fase 2 — vragen extra werk:

| Taal | Code | Waarom later |
|------|------|--------------|
| العربية | ar | van rechts naar links: hele lay-out spiegelen (`FlowDirection`) |
| עברית | he | idem |
| हिन्दी | hi | lettertype/weergave testen |
| ไทย | th | lettertype/weergave testen, geen spaties tussen woorden |

## Todo

### Basis
- [x] `AppLocalization` ombouwen: taalcode i.p.v. `bool Dutch`, vertaalbestanden laden, terugval op Engels
- [x] `TF(nl, en, args)` toevoegen voor teksten met waarden (eigen naam, geen `T`-overload: `var t = AppLocalization.T;` moet blijven werken)
- [x] Alle geïnterpoleerde teksten omgezet naar `{0}`-vorm
- [x] Laatste vaste teksten (venstertitel Auto delete, Reden-kolom, update-fout) vertaalbaar; low-level foutmeldingen naar Engels
- [x] Taalkeuze in Instellingen: lijst met alle talen in hun eigen naam (alleen talen met een bestand); `auto` kiest de Windows-taal als die ondersteund wordt
- [x] Bestaande instelling `nl`/`en` blijft werken; import accepteert alle taalcodes

### Hulpmiddelen
- [x] `dotnet run --project tools/LocalizationCheck` haalt alle Engelse zinnen uit de code → `Languages/_source.json` (Engels → Nederlands, voor vertalers)
- [x] Controle: per taal ontbrekende / overbodige / kapotte (`{0}` mist) vertalingen; `-- --write` ruimt op en sorteert
- [ ] Datum- en getalnotatie volgen de gekozen taal (`AppLocalization.Culture` bestaat, wordt nog niet overal gebruikt)

### Vertalen (fase 1)
- [x] Duits (proef)
- [x] Vertalingen voor de overige 23 nieuwe talen schrijven (alle 24 bestanden 253/253, gecontroleerd met LocalizationCheck)
- [x] Vaktermen per taal gelijk trekken met Windows' eigen woorden (Prullenbak, Taakbeheer, Startmenu, Program Files …), zodat het klinkt als Windows zelf
- [ ] Moedertaalsprekers laten meelezen (alles is automatisch vertaald; alleen Duits is in de app bekeken)
- [x] Vermelden dat vertalingen automatisch zijn gemaakt + uitnodiging om te verbeteren via GitHub (taal-hint in Instellingen)

### Lay-out
- [ ] Langste talen testen (Duits, Fins, Hongaars, Grieks): knoppen, vaste breedtes (ComboBox 150, kolom "Map/Registry" 90), instellingenpagina
- [ ] CJK (Japans, Koreaans, Chinees) testen: lettertype, regelhoogte
- [ ] Contextmenu in Verkenner ("Verwijderen met Drop Uninstaller") volgt de gekozen taal
- [x] Windows-meldingen en tray-menu vertaald (lopen via `T`/`TF`)

### Buiten de app
- [ ] Installer: Inno Setup-talen toevoegen (Inno levert de meeste al mee) + de vaste Nederlandse taken vertalen
- [ ] Over-pagina: intro-tekst per taal of op Engels terugvallen
- [ ] README / winget-beschrijving: vermelden welke talen er zijn

### Fase 2
- [ ] Rechts-naar-links ondersteuning (Arabisch, Hebreeuws)
- [ ] Hindi, Thai
