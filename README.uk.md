# Switch-SMAPI

[English](README.md) | [Русский](README.ru.md) | **Українська** | [中文](README.zh.md)

[![License: MIT](https://img.shields.io/badge/license-MIT-blue.svg)](LICENSE)
[![Upstream SMAPI](https://img.shields.io/badge/upstream%20SMAPI-4.5.2-green.svg)](https://github.com/Pathoschild/SMAPI)
[![Target](https://img.shields.io/badge/target-Switch%20V2%20(Mariko)%20%7C%20HOS%2023.6.0-red.svg)](#цільове-середовище)

> **Примітка про форк**
> Це форк [jackson-72811/Switch-Smapi](https://github.com/jackson-72811/Switch-Smapi), який підтримує
> [DreadLord025](https://github.com/DreadLord025/Switch-Smapi). Спочатку проєкт створювався й тестувався для
> **Nintendo Switch V2 (Mariko)** на прошивці **23.6.0** з кастомною прошивкою **UltraNX 3.1 R4**
> (на базі Atmosphere 1.12.3) та грою **Stardew Valley 1.6.15.13** (Global `0100E65002BB8000` /
> Japan `01009DF004CBC000`). Тепер його **перероблено на вбудовуваний плагін для утиліти
> [StardewMAPI-nx](https://github.com/DreadLord025/StardewMAPI-nx)**, а не лише на паралельний модуль
> Atmosphere `exefs/subsdk9`. Див. розділ [Режим вбудовуваного плагіна](#режим-вбудовуваного-плагіна).

## Навіщо потрібен цей форк

Оригінальний Switch-Smapi намагався впровадити нативний ARM64-бутстрап як `subsdk9`, захукати Mono й
завантажити SMAPI з managed-модами в офіційну версію гри для Switch. Під час аудиту ми довели, що
**Stardew Valley 1.6.15.13 на Switch скомпільована BRUTE у нативний C++ і не містить Mono-рантайму чи
managed-збірок** (у процесі лише `main` + `sdk` NSO). На цій версії бутстрап може лише безпечно завершити
роботу після запису логу; завантажувати SMAPI-моди він не може.

Форк зберігає й розвиває корисну частину роботи:

- повний аудит оригінального завантажувача (~20 справжніх багів виправлено: текстовий `main.npdm`-заповнювач,
  неправильна магія MOD0, зламані права на запис коду, зламана managed-збірка й пакування);
- **публічний API оригінального SMAPI 4.5.2**, вендорений і скомпільований у сумісний `StardewModdingAPI.dll`
  шим, плюс дослівний `SMAPI.Toolkit.CoreInterfaces.dll`;
- нативний рушій хуків, патчер NPDM, інструменти пакування/встановлення та документацію;
- чистий інтерфейс для використання як **вбудовуваного плагіна** у StardewMAPI-nx.

Щоб реально запускати SMAPI-моди на Switch, використовуйте **StardewMAPI-nx**: утиліта збирає homebrew NRO
з вашої власної десктопної копії Stardew Valley 1.6.15.x із Mono AOT, MonoGame DesktopVK + Mesa NVK
(Vulkan) і заздалегідь вбудованими модами. Цей репозиторій постачає для неї вбудовуваний шар сумісності SMAPI
та правила завантаження модів.

У складі **StardewMAPI-nx 1.1.0 (stable)** вбудований шар також отримує dirty-tracked watchers, інкрементальні снепшоти інвентарів/скринь, легше підняття подій, тротлінг повторюваних помилок модів (однакові помилки пишуться в лог раз на 10 с) та опційний профайлер оновлень/хендлерів.

## Цільове середовище

| Параметр | Значення |
|---|---|
| Консоль | Nintendo Switch V2 (Mariko) |
| Прошивка | HOS 23.6.0 |
| CFW | UltraNX 3.1 R4 (на базі Atmosphere 1.12.3, патч SDMMC) |
| Гра | Stardew Valley 1.6.15.13 (Global `0100E65002BB8000`, Japan `01009DF004CBC000`) |
| Збірка гри | BRUTE C++ `main` (build ID `e7f845093e8cbc68dacf011ccb620d66`) |

## Оригінальний SMAPI 4.5.2

Оригінальний [SMAPI](https://github.com/Pathoschild/SMAPI) тегу **4.5.2** (коміт
`821167e5c511bf3a2d98f604e5e838561c469219`) вендорено в `upstream/SMAPI/` та інтегровано так:

- `src/compat/SMAPI.Toolkit.CoreInterfaces/` дослівно компілює upstream-інтерфейси в
  `SMAPI.Toolkit.CoreInterfaces.dll` (4.5.2.0).
- `src/compat/StardewModdingAPI/` збирає публічний API 4.5.2 (`IModHelper`, `Mod`, `SButton`,
  `SemanticVersion`, `Translation`, події, енуми, утиліти) та адаптери до внутрішнього рушія;
  `0Harmony.dll` — рантайм-збірка з upstream SMAPI.
- `src/managed/SwitchSMAPI/` — ядро (завантажувач модів, реєстр, події, ввід, контент/дані/переклади,
  емуляція платформи, логування).

## Основні виправлення

Повний звіт: [docs/AUDIT.md](docs/AUDIT.md). Ключове:

- Видалено невалідний текстовий `main.npdm` (Horizon відхиляв би запуск гри).
- Виправлено зміщення та біти FsAccessFlag у патчері NPDM (перевірено на виводі `npdmtool`).
- Виправлено магію MOD0 (`0x30444F4D`), перелік модулів і межі пошуку експортів.
- Запис коду через `svcSetMemoryAttribute` замінено на RW-alias (`svcMapProcessMemory` + handle процесу),
  скидання кешів і перевірку переносимого прологу; пул заглушок перенесено в `.text`.
- Виправлено нативну збірку (`-fPIE`, `ELF2NSO`, релокації) та managed-збірку (посилання XNA, поліфіли
  netstandard2.0, копіювання `0Harmony.dll`).
- Виправлено шляхи пакування (`sdmc:/SMAPI/`), додано `StardewModdingAPI.dll` / CoreInterfaces, безпечний ZIP.
- Виправлено залежності модів (цикли/дублікати), резолвер збірок, перевірку шляхів, ротацію логів, опитування
  вводу, неоднозначності рефлексії, алокації подій тощо.

## Структура репозиторію

```
Switch-Smapi/
├── atmosphere/                       Заглушки Atmosphere (лише legacy-режим)
├── src/native/                       ARM64 C++ бутстрап (legacy Atmosphere-модуль)
├── src/managed/SwitchSMAPI/          Ядро C#
├── src/compat/StardewModdingAPI/     SMAPI 4.5.2 compat-шим
├── src/compat/SMAPI.Toolkit.CoreInterfaces/  Upstream-інтерфейси
├── upstream/SMAPI/                   Джерела upstream SMAPI 4.5.2
├── docs/AUDIT.md, ARCHITECTURE.md    Аудит та архітектура
├── tools/                            Пакування, інсталятор, NPDM-патчер
└── mods/SampleMod/                   Приклад мода
```

## Збірка

Потрібні .NET SDK 8+ (перевірено на 10.0.401), Python 3, Docker або devkitPro devkitA64 для нативної збірки.

```bash
# 1. Reference-збірки для компіляції (лише метадані)
python3 tools/fetch_reference_assemblies.py

# 2. Managed-рушій + SMAPI 4.5.2 compat
dotnet build src/managed/SwitchSMAPI.sln --configuration Release

# 3. Нативний бутстрап (Docker)
docker run --rm -v "$PWD/src/native:/work" -w /work devkitpro/devkita64:latest \
  bash -lc '. /etc/profile.d/devkit-env.sh && make -j4'

# 4. Опційно ZIP (legacy Atmosphere-розкладка)
python3 tools/package_mod.py --version 1.0.0
```

Деталі та генерація NPDM зі свого дампу — у [BUILDING.md](BUILDING.md).

## Режим вбудовуваного плагіна

У **StardewMAPI-nx** цей репозиторій підключено git-submodule `external/Switch-Smapi`.
Embedded-профіль використовує:

- `StardewModdingAPI.dll`, `SMAPI.Toolkit.CoreInterfaces.dll`, `0Harmony.dll`, `Newtonsoft.Json.dll`;
- правила маніфестів/семантичних версій і семантику завантажувача модів;
- метадані для офлайн-патчера IL (Harmony-патчі застосовуються до AOT).

Atmosphere-специфічні частини (`src/native` subsdk9-бутстрап, `main.npdm`, IPS-генератор, розкладка `exefs`,
`tools/package_mod.py`/`install.py`) в embedded-режимі **не використовуються** — їх замінюють лаунчер
StardewMAPI-nx, тулчейн Mono AOT та офлайн-патчер. Плановані профіль/експорт описані в батьківському
репозиторії (`docs/research/switch-smapi-embedded.md`).

## Ліцензія

MIT — див. [LICENSE](LICENSE). Вендорений SMAPI зберігає власну ліцензію (`upstream/SMAPI/LICENSE.txt`).

## Подяки

Особлива подяка всім, чия праця зробила цей проєкт можливим:

- **Еріку «ConcernedApe» Барону** та команді Stardew Valley — за саму гру, одну з найулюбленіших у світі.
- **Pathoschild і контриб'юторам SMAPI** — за оригінальний Stardew Modding API, документацію, тулкіт і
  екосистему модів.
- **Оригінальному автору Switch-Smapi (jackson-72811)** — за початковий каркас та ідеї порту на Switch.
- **Sickhead Games** — за консольні порти MonoGame і BRUTE; їхня робота лежить в основі офіційної Switch-версії,
  хоча наш проєкт не використовує їхні пропрієтарні інструменти.
- **Команді MonoGame** — за відкритий фреймворк і бекенд DesktopVK/Vulkan.
- **Команді Atmosphere-NX та UltraNX (redraz)** — за CFW, завдяки якій можливі homebrew та це дослідження.
- **devkitPro, libnx, switch-tools, Mesa/NVK і SDL2** — за відкритий homebrew-тулчейн.
- **Andreas Pardeike (pardeike) і контриб'юторам Harmony/MonoMod** — за бібліотеку патчингу.
- **exelix11 (mono-nx) і JohnUzoka (mono-nx / terrabuilder-nx)** — за доведення, що .NET-ігри можна запускати
  на Switch homebrew через Mono AOT.
- **StardewModders (mod-reference-assemblies)** — за публічні reference-збірки для CI.
- Усім авторам модів і тестувальникам у спільнотах Stardew Valley та Switch homebrew.

Дякуємо за вашу працю! ❤️
