# ProgramTabs v0.1

Toont open vensters van **elk** Windows-programma als tabs, met een tabbalk boven het venster in de stijl van Groupy en TidyTabs. Achtergrond en vergelijking met bestaande tools: [ONDERZOEK.md](ONDERZOEK.md).

## Installeren op een andere pc (bv. werklaptop)
1. Download `ProgramTabs.exe` van de [laatste release](https://github.com/KurtSchaut/program-tabs/releases/latest).
2. Start het. Windows SmartScreen kan waarschuwen omdat het programma niet digitaal ondertekend is. Kies dan "Meer informatie" → "Toch uitvoeren". Op een bedrijfslaptop kan IT dit blokkeren.
3. Rechtsklik op het tray-icoon → **Installeren voor deze gebruiker…**. Het programma wordt gekopieerd naar `%LOCALAPPDATA%\Programs\ProgramTabs`, start voortaan met Windows, en kan zichzelf bijwerken zonder admin-rechten.

## Portable gebruiken (bv. vanaf een USB-stick)
`ProgramTabs.exe` is één bestand zonder installatie. Wil je ook dat de instellingen meeverhuizen en er niets in `%APPDATA%` of het register komt:
1. Zet `ProgramTabs.exe` in een map naar keuze.
2. Maak naast de exe een leeg bestand `portable.txt`.
3. Start de exe. Vaste tabs, namen, kleuren en werkruimtes staan voortaan in de map `ProgramTabs-data` naast de exe.

Gebruik in portable-modus niet "Installeren voor deze gebruiker…". Bijwerken werkt gewoon, op de plek waar de exe staat.

## Updates
- ProgramTabs controleert een minuut na het starten en daarna dagelijks of er op GitHub een nieuwere release is. Is die er, dan verschijnt een melding. Klik erop om bij te werken.
- Zelf controleren: tray-menu → **Controleren op updates**. De huidige versie staat in hetzelfde menu.
- Bijwerken = de nieuwe exe downloaden, de SHA-256-checksum controleren, de oude exe vervangen en herstarten. Je vensters blijven open.
- Een nieuwe versie publiceren (op de ontwikkel-pc): `.\release.ps1 -Version 0.3.0 -Notes "Wat er nieuw is"`. Dat zet het versienummer, bouwt, commit, tagt, pusht en maakt de GitHub-release met de exe en de checksum.

## Bouwen
Een SDK installeren is niet nodig: het script gebruikt de C#-compiler die in Windows zit (.NET Framework 4.x).

```bat
build.cmd
```

Resultaat: `bin\ProgramTabs.exe`.

## Starten
```bat
bin\ProgramTabs.exe                 :: groepeert meteen alle vensters (één groep per scherm)
bin\ProgramTabs.exe --no-group      :: start passief, groeperen met Ctrl+Alt+G
bin\ProgramTabs.exe --split         :: groeperen en meteen in twee delen splitsen (--split 3 = drie)
bin\ProgramTabs.exe --only notepad,mspaint   :: alleen deze processen (handig om te testen)
bin\ProgramTabs.exe --log pt.log    :: logbestand
bin\ProgramTabs.exe --list          :: toont alleen welke vensters tabs zouden worden (verandert niets)
```
Er draait altijd maar één instantie. Het programma zit in het systeemvak (tray). Rechtsklik daar voor het menu en om af te sluiten.

## Bediening
| Actie | Wat het doet |
|---|---|
| Klik op een tab | Naar dat venster wisselen |
| × op een tab | Venster sluiten (zoals het kruisje van het programma zelf) |
| Middelklik op een tab | Venster sluiten, zoals in Chrome (zoals het kruisje: het programma vraagt zelf nog om niet-opgeslagen werk). Vaste tabs zijn beschermd. Losmaken kan via rechtsklik, naar buiten slepen of Ctrl+Alt+T. |
| Tab slepen binnen de balk | Volgorde aanpassen |
| Tab naar buiten slepen | Losmaken. Laat je los op een andere tabbalk, dan verhuist het venster naar die groep. |
| Venster (titelbalk) op een tabbalk slepen | Toevoegen aan die groep (de balk licht op) |
| Scrollwiel op de balk | Volgende/vorige tab |
| Dubbelklik op een leeg deel van de balk | Groep maximaliseren / terugzetten |
| Slepen op een leeg deel van de balk | Hele groep verplaatsen (zoals een titelbalk); met Shift naar een FancyZones-zone |
| Rechtsklik op een tab | Vastzetten, hernoemen, alleen icoon, losmaken, sluiten, groep opheffen |
| Pictogram bij de klok → "Werkruimtes" | "Huidige indeling opslaan als…" bewaart de open tabs, de vaste tabs en het aantal delen onder een naam (`%APPDATA%\ProgramTabs\workspaces.txt`). Openen met één klik: vensters die al open staan worden tabs, programma's die niet draaien worden gestart (een webpagina of map wordt opnieuw geopend), vaste tabs komen terug en het gesplitste beeld wordt hersteld. "Openen bij het starten" doet dat bij het opstarten van ProgramTabs. |
| Pictogram bij de klok → "Instellingen…" | Venster met navigatie links en de pagina's: **Algemeen** (automatisch toevoegen, alleen hetzelfde programma groeperen, tabbalk verbergen bij één tab, voorbeeld bij zweven, starten met Windows, updates), **Programma's** (uitsluiten, kleur en eigen naam per programma), **Vaste tabs** (naam, startopdracht, volgorde, losmaken), **Werkruimtes** (openen, opslaan, bij het starten, verwijderen), **Sneltoetsen** en **Back-up** (exporteert alles naar één `.ptsettings`-bestand en importeert het op een andere computer; de oude instellingen blijven als `.bak` staan en ProgramTabs start opnieuw). Wijzigingen gelden meteen. |
| Rechtsklik → "Andere tabs sluiten" / "Tabs rechts sluiten" | Sluit die vensters; vaste tabs blijven staan en programma\'s vragen nog om niet-opgeslagen werk. |
| Muis op een tab laten rusten | Na een halve seconde verschijnt onder de tabbalk een voorbeeld van dat venster, met de titel erboven. Geldt voor tabs die niet al zichtbaar zijn, ook als het venster geminimaliseerd is. Uit te zetten via het pictogram bij de klok → "Voorbeeld tonen bij zweven over een tab" (`options.txt`). |
| Rechtsklik → "Kleur voor …" | Geeft alle tabs van dat programma een kleur (8 kleuren): gekleurde achtergrond, bij de actieve tab ook de balk bovenaan en bij de andere tabs een streep onderaan. Opgeslagen in `%APPDATA%\ProgramTabs\colors.txt`. |
| Volgorde van de tabs | Een nieuwe tab komt standaard naast de andere tabs van hetzelfde programma te staan. Vaste tabs staan altijd vooraan en doen hier niet aan mee. Sleep je een tab zelf ergens anders heen, dan blijft hij daar staan. |
| Venster op volledig scherm | Een presentatie, gedeeld scherm of video op volledig scherm wordt nooit een tab en niet verkleind. De tabbalken op dat scherm verdwijnen zolang het vooraan staat. |
| Rechtsklik → "Nooit als tab tonen (…)" | Maakt het programma los en toont het nooit meer als tab. Terugzetten via het pictogram bij de klok → "Uitgesloten programma's". |
| Rechtsklik → "Alle vensters van … sluiten (n)" | Sluit in één keer alle vensters van dat programma (bv. alle Word-documenten). Vaste tabs blijven open, en het programma vraagt zelf nog om niet-opgeslagen werk op te slaan. |
| **Ctrl+Alt+G** | Alle vensters groeperen |
| **Ctrl+Alt+S** | Gesplitst beeld aan/uit |
| **Ctrl+Alt+T** | Actief venster toevoegen aan of losmaken uit een groep |
| **Ctrl+Alt+PgDn / PgUp** | Volgende/vorige tab |
| **Ctrl+Alt+U** | Alles losmaken |

## Gesplitst beeld (vensters naast elkaar)
Vergelijkbaar met *Nieuw venster* in Excel: de groep wordt in delen verdeeld, en **alle delen tonen dezelfde tabs**. In de uitleg hieronder is "helft" telkens één zo'n deel.

- **Kloon toevoegen:** de knop **+** rechts op de tabbalk voegt een extra deel toe: een kloon van het venster met dezelfde tabs. Het nieuwe deel ontstaat door het huidige deel te halveren. Herhaal dat voor drie, vier, vijf of meer delen. Elk deel kun je daarna los verslepen, ook naar een ander scherm of naar een FancyZones-zone (zie verder).
- **Een deel sluiten:** de knop × naast de +, of rechtsklik op een tab → "Dit deel sluiten". Ligt er een deel precies naast of onder, dan neemt dat de vrijgekomen ruimte in.
- **Ctrl+Alt+S** en het tray-menu zetten gesplitst beeld aan (twee delen) of helemaal uit (alles weer één deel).
- Starten met `--split` geeft twee delen, `--split 3` drie even brede delen (tot 8).
- In elke helft kies je zelf welke tab je ziet. Een stipje onder een tab betekent dat die tab in de andere helft getoond wordt.
- Kies je in beide helften **hetzelfde venster**, dan staat het echte venster in de helft waar je het laatst koos. De andere helft toont een **live spiegelbeeld** (DWM-thumbnail, zoals de taakbalkvoorbeelden). De tab heet dan "Spiegel · …" en heeft een gestippelde accentstreep. Klik op het spiegelbeeld en het echte venster verhuist naar die helft.
- Een tab naar de tabbalk van de andere helft slepen toont hem daar.
- Een venster maximaliseren in gesplitst beeld laat alleen dat deel het scherm vullen (onder zijn tabbalk); de andere delen blijven eronder staan. Nogmaals maximaliseren, of dubbelklikken op een leeg deel van de balk, zet het deel terug.
- Een programma kan zijn eigen venster niet echt dupliceren via ProgramTabs. Alleen programma's die dat zelf ondersteunen (Excel, Word, Verkenner) kunnen een tweede, *bewerkbaar* venster op hetzelfde document openen. Het spiegelbeeld kun je alleen bekijken.

## Samen met FancyZones (PowerToys)
ProgramTabs werkt naast FancyZones. Je kunt een groep in een zone zetten in plaats van, of samen met, het gesplitst beeld.

- **Pak de tabbalk vast op een leeg stuk (niet op een tab of knop), houd Shift ingedrukt (of de toets die je in FancyZones hebt ingesteld) en sleep naar een zone.** De tabbalk gedraagt zich daarbij als de titelbalk van het venster: hij verplaatst het hele venster. Je kunt ook nog altijd het venster zelf bij zijn titelbalk pakken. De tabbalk en het venster vullen dan samen de zone: de balk neemt de bovenste strook, het venster de rest. Alle tabs van de groep verhuizen mee.
- Hetzelfde gebeurt als FancyZones het venster zelf verplaatst: met Win+pijltjes (als je dat daar aanzet), of na een andere indeling of schermresolutie.
- In **gesplitst beeld** kun je elk deel apart naar een eigen zone slepen. Heb je bv. twee schermen met elk drie zones, klik dan op + tot je zes delen hebt en sleep elk deel naar zijn zone. Alle delen tonen dezelfde tabs, dus je kiest per zone welk venster je daar ziet.
- Gewoon slepen zonder zone, of het formaat aanpassen aan een rand, werkt zoals altijd.
- Staat in FancyZones *Nieuwe vensters naar hun laatst bekende zone verplaatsen* aan, dan blijft een nieuw venster toch als tab bij zijn groep.
- De tabbalk zelf doet niet mee in FancyZones. Een heel lage zone (minder dan 120 pixels onder de balk) is te klein voor balk plus venster; daar staat de balk boven het venster, zoals buiten een zone.

Hoe het werkt: FancyZones zet een gesnapt venster precies op de zone en geeft het een merkteken (venstereigenschap `FancyZones_zones`). ProgramTabs ziet die verplaatsing en schuift de bovenkant van het venster één balkhoogte omlaag.

## Vastgezette tabs (bv. Outlook-mail en -agenda)
- **Rechtsklik op een tab → "Tab vastzetten".** Vastgezette tabs staan altijd vooraan, zijn compact (alleen het eerste deel van de titel, bv. "Postvak IN" of "Agenda") en hebben een speldje in plaats van ×.
- Ze zijn beschermd tegen ongelukjes in de tabbalk: er is geen ×, "Venster sluiten" staat uit, middelklikken sluit ze niet, en naar buiten slepen of Ctrl+Alt+T maken ze niet los.
- **Ze worden onthouden**, ook na het herstarten van ProgramTabs. Opent het programma later zo'n venster, dan wordt het automatisch weer de vaste tab.
- **Gesloten (bv. met het kruisje van Outlook zelf)?** De tab blijft staan, gedimd met een stippelrand. Klik erop om het programma opnieuw te openen. Bij klassieke Outlook opent dat meteen de juiste map (`/select outlook:calendar`, `/select outlook:inbox`).
- **Browsers** (Chrome, Edge, Brave, Firefox, …): bij het vastzetten wordt het webadres uit de adresbalk bewaard. Heropenen opent die pagina in een eigen venster (`--new-window "https://…"`). De tab wordt herkend aan de sitenaam (bv. "Gmail"), niet aan de wisselende paginatitel.
- **Verkenner**: bij het vastzetten wordt de map bewaard (ook bij Windows 11-tabbladen). Heropenen opent die map in plaats van Start. Bekende mappen vallen terug op `shell:Downloads`, `shell:Personal`, ….
- Tellers zoals "(28)" in titels worden genegeerd bij het herkennen.
- **Rechtsklik → "Startopdracht wijzigen…"** laat je zelf instellen wat een gesloten vaste tab opent (programma + startargumenten).
- Losmaken: rechtsklik → "Niet meer vastzetten".
- Herkenning gebeurt op programmanaam + het begin van de titel (vóór " - "). De lijst staat in `%APPDATA%\ProgramTabs\pinned.txt` (proces, titel-begin, programma, startargumenten, gescheiden door een tab) en kun je met de hand aanpassen.
- Beperking: ProgramTabs kan het kruisje van het programma zelf niet uitschakelen. Het vangt dat op met de gedimde tab en heropenen met één klik.

## Tabs hernoemen of alleen het icoon tonen
Rechtsklik op een tab → **Naam en weergave**:
- **Naam wijzigen (alleen dit venster)…**: een eigen naam voor deze tab. Laat je het veld **leeg**, dan toont de tab **alleen het icoontje**, als een smal tabje.
- **Naam wijzigen (altijd voor *programma*)…**: geldt voor **elk venster van dat programma, ook in de toekomst** (bv. elk Claude-venster heet voortaan "Claude", of is altijd een icoontje). Herkenning gebeurt op programmanaam, niet op venstertitel.
- **Alleen icoon (dit venster / altijd voor *programma*)**: icoon-weergave aan/uit.
- **Standaardnaam herstellen** wist de instelling van deze tab. **Naam voor *programma* vergeten** wist de programma-instelling.
- Zweef over een tab om de volledige venstertitel te zien (handig bij icoon-tabs).

Wat waar bewaard wordt (de meest specifieke instelling wint):
1. **Vastgezette tab**: in `pinned.txt`, blijft bewaard.
2. **Alleen dit venster**: zolang het venster open is.
3. **Altijd voor dit programma**: in `%APPDATA%\ProgramTabs\labels.txt` (proces, naam, icoon), blijft bewaard.

## Maximaliseren
Een venster maximaliseren maximaliseert de hele groep: alle vensters vullen dan het scherm onder de tabbalk. Het venster zelf blijft technisch ongemaximaliseerd, dus de knop in de titelbalk blijft "maximaliseren" tonen. Nogmaals op die knop klikken zet de groep terug op de vorige grootte. In gesplitst beeld geldt dit per deel. Nieuwe vensters worden automatisch als tab toegevoegd zodra "alle vensters groeperen" actief is. Dat kun je uitzetten in het tray-menu.

## Hoe het werkt (kort)
- `WindowUtil.IsTabbable` past dezelfde regels toe als Alt+Tab om te bepalen welke vensters meedoen.
- Alle vensters van een groep krijgen exact dezelfde **zichtbare** rand (DWM extended frame bounds). Het actieve venster ligt bovenaan.
- `TabStrip` is een randloos venster dat nooit de focus neemt (`WS_EX_NOACTIVATE`) en direct boven het actieve venster staat.
- `Manager` luistert met `SetWinEventHook` naar foreground-, verplaats-, minimaliseer-, show/hide/destroy- en titel-events. Na het verplaatsen of schalen volgen de andere vensters met een kleine vertraging.
- Er wordt niets verborgen of "ingebed". Sluit of crasht ProgramTabs, dan blijven alle vensters gewoon staan.

## Bekende beperkingen van v0.1
- Vensters van programma's die als administrator draaien kunnen niet verplaatst worden, tenzij ProgramTabs zelf ook als administrator draait.
- Programma's met een minimumgrootte (bv. Paint) kunnen iets groter blijven dan de groep.
- Groepen worden niet opgeslagen tussen sessies.
- Met veel tabs worden ze smal. Er is nog geen overloopmenu.
- Instellingen staan in tekstbestanden; het instellingenvenster (pictogram bij de klok → "Instellingen…") toont wat er is opgeslagen en kan alles exporteren en importeren. Uitsluiten per programma kan via rechtsklik → "Nooit als tab tonen" (opgeslagen in `%APPDATA%\ProgramTabs\nevertab.txt`, terugzetten via het pictogram bij de klok) of met `--only`.
- Een naam voor "alleen dit venster" verdwijnt als het venster sluit. Kies "altijd voor *programma*" of zet de tab vast om hem te bewaren.
