# Shutdown Timer

Вимикає комп’ютер через заданий час. Окремий застосунок, який також працює разом із годинником DeskFences.

## Як користуватися
- Відкрийте **Shutdown Timer** з меню «Пуск». Задайте години й хвилини (кнопки −/+, коліщатко миші, стрілки або з клавіатури) чи виберіть готовий варіант (15 хв … 3 год) і натисніть **Запустити**. Під полями видно, о котрій комп’ютер вимкнеться.
- Поки таймер іде, у вікні видно, скільки лишилося, і кнопки **Пауза / Продовжити** та **Скасувати таймер**.
- Якщо закрити вікно, таймер працює далі зі значка в треї: клік — відкрити вікно, ПКМ — пауза, скасування, «Вимкнути через ▸ …», вихід. Без запущеного таймера застосунок сам закривається.
- За хвилину до кінця Windows показує своє попередження й вимикає комп’ютер, закриваючи програми. Пауза чи скасування в цю хвилину ще зупиняють вимкнення.

## Разом із DeskFences
Таймер один на обидва застосунки (`%APPDATA%\ShutdownTimer\timer.txt`). Запущений у Shutdown Timer — одразу видно на годиннику DeskFences, і навпаки; пауза й скасування з будь-якого місця діють на той самий таймер. Комп’ютер вимикає той застосунок, що зараз запущений, тож закривати Shutdown Timer можна, якщо працює DeskFences.

## Встановлення і видалення
`dist\ShutdownTimerSetup.exe` — встановлює лише для вашого користувача в `%LOCALAPPDATA%\Programs\Shutdown Timer`, без прав адміністратора; ярлик у меню «Пуск» (і за бажанням на робочому столі), запис у «Параметри ▸ Програми». Оновлення не зупиняє запущений таймер.

| Команда | Що робить |
|---|---|
| `ShutdownTimerSetup.exe /S` | встановити або оновити без вікон |
| `Uninstall.exe /uninstall /S` | видалити без вікон |
| `ShutdownTimer.exe --pause` / `--resume` / `--cancel` | керувати таймером |
| `ShutdownTimer.exe --quit` | закрити застосунок (таймер лишається) |

## Збірка
```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1
```
Результат: `bin\ShutdownTimer.exe` і `dist\ShutdownTimerSetup.exe`. `src\TimerCore.cs` — та сама копія, що й у DeskFences (`DeskFences\src\TimerCore.cs`); змінюючи одну, оновіть і другу.

## Завантаження
Готовий інсталятор — на сторінці [Releases](../../releases/latest): файл `ShutdownTimerSetup.exe`.

## Ліцензія
[MIT](LICENSE) © 2026 BlackHawk Ltd

## Code signing policy
Free code signing provided by [SignPath.io](https://about.signpath.io), certificate by [SignPath Foundation](https://signpath.org)

- Committers and reviewers: [rodnikur-blackhawk](https://github.com/rodnikur-blackhawk)
- Approvers: [rodnikur-blackhawk](https://github.com/rodnikur-blackhawk)

Підписуються лише файли, зібрані GitHub Actions із цього репозиторію (`.github/workflows/release.yml`); кожен реліз схвалюється вручну.

## Privacy policy
This program will not transfer any information to other networked systems unless specifically requested by the user or the person installing or operating it.

Програма нічого не надсилає в мережу. Налаштування зберігаються лише на вашому комп’ютері.
