import { createContext, useContext, useEffect, useMemo, useState, type PropsWithChildren } from 'react'
import { selectPlural, type PluralCategory } from '@/shared/lib/plural'

export type Language = 'en' | 'ru'
export type DateStyle = 'regional' | 'compact'
export type RefreshInterval = 'manual' | '5s' | '10s' | '30s' | '60s'

const storageKey = 'restoreme-language'
const dateStyleStorageKey = 'restoreme-date-style'
const refreshIntervalStorageKey = 'restoreme-refresh-interval'

const dictionaries: Record<Language, Record<string, string>> = {
  en: {},
  ru: {
    'Dry run': 'Проверка без записи',
    'Full restore': 'Полное восстановление',
    'Restore job queued': 'Восстановление поставлено в очередь',
    'Dry run (verify only, no data written)': 'Проверить контрольную сумму без записи в место восстановления',
    'Target name': 'Новое имя',
    'File or folder name': 'Имя файла или папки',
    'Keep original name': 'Оставить исходное имя',
    'Leave blank to use the displayed source. Enter a name without a path to restore alongside it.': 'Пустое поле означает восстановление по указанному адресу. Чтобы восстановить рядом, укажите новое имя без пути.',
    'Older backup. Check the current policy destination before restoring.': 'Старая копия. Перед восстановлением проверьте назначение из текущей политики.',
    'This will overwrite existing data at the target location. Size: {size}': 'Существующие данные в месте восстановления могут быть заменены. Размер копии — {size}',
    'Restore backup — Source': 'Восстановление — источник',
    'Restore backup — Target': 'Восстановление — назначение',
    'Restore backup — Confirm': 'Восстановление — подтверждение',
    'Target agent': 'Агент назначения',
    'Select agent...': 'Выберите агента…',
    'Queueing...': 'Добавление в очередь…',
    'Type "{name}" to confirm': 'Для подтверждения введите «{name}»',
    'Mode': 'Режим',
    Account: 'Аккаунт',
    Actions: 'Действия',
    'Verify now': 'Проверить',
    'Verifying...': 'Проверка...',
    Verified: 'Цел',
    Corrupt: 'Повреждён',
    Unverified: 'Не проверен',
    'Integrity verified': 'Целостность подтверждена',
    'Integrity check failed': 'Проверка целостности не пройдена',
    'Integrity check skipped': 'Проверка пропущена (объект слишком большой)',
    'Re-hash the stored object and compare to its recorded checksum':
      'Перечитать объект из хранилища и сверить SHA256 с сохранённым',
    'Integrity scrub schedule': 'Расписание проверки целостности',
    'Periodically re-hash stored backups to detect silent corruption.':
      'Периодически перехэшировать хранимые копии для обнаружения тихого повреждения.',
    'Every (days)': 'Каждые (дней)',
    'At time (UTC)': 'Во сколько (UTC)',
    'Batch size': 'Размер партии',
    'Next run': 'Следующий запуск',
    'Integrity schedule saved': 'Расписание сохранено',
    'Could not save settings': 'Не удалось сохранить настройки',
    Save: 'Сохранить',
    Active: 'Активен',
    'Active policies': 'Активные политики',
    'Active users': 'Активные пользователи',
    Admin: 'Администратор',
    Administrator: 'Администратор',
    'Administrator access required': 'Требуется доступ администратора',
    Agent: 'Агент',
    'Agent health': 'Здоровье агентов',
    'Agent name': 'Имя агента',
    Agents: 'Агенты',
    Approvals: 'Подтверждения',
    Artifacts: 'Артефакты',
    Backups: 'Копии',
    'Backup activity trend': 'Динамика резервных копий',
    'Backup console': 'Консоль резервного копирования',
    'Backup Policies': 'Политики резервного копирования',
    'Backup protection, at a glance.': 'Защита резервных копий на одном экране.',
    'Calm backup confidence': 'Уверенность в резервных копиях без суеты',
    'Calm backup operations console': 'Спокойная консоль резервного копирования',
    Cancel: 'Отмена',
    'Change password': 'Смена пароля',
    'Change user password': 'Сменить пароль пользователя',
    'Completed backups will appear here as recoverable artifacts.': 'Завершенные копии появятся здесь как восстанавливаемые артефакты.',
    Completed: 'Завершено',
    'Confirm new password': 'Подтвердите новый пароль',
    'Confirm password': 'Подтвердите пароль',
    Created: 'Создано',
    'Create backup policy': 'Создать политику резервного копирования',
    'Create policy': 'Создать политику',
    'Create user': 'Создать пользователя',
    'Current session': 'Текущая сессия',
    'Current password': 'Текущий пароль',
    Dark: 'Темная',
    'Dark theme': 'Темная тема',
    Dashboard: 'Панель',
    Delete: 'Удалить',
    'Delete user': 'Удалить пользователя',
    'Active sessions': 'Активные сессии',
    'Devices with an active session on your account. Sign out any you don’t recognise.':
      'Устройства с активной сессией в вашем аккаунте. Завершите те, что не узнаёте.',
    'This device': 'Это устройство',
    'Last used': 'Последняя активность',
    'No active sessions.': 'Активных сессий нет.',
    'Sign out everywhere': 'Выйти на всех устройствах',
    'Session signed out': 'Сессия завершена',
    'Unable to sign out session': 'Не удалось завершить сессию',
    'Signed out everywhere': 'Выполнен выход на всех устройствах',
    'Unable to sign out': 'Не удалось выйти',
    'End sessions': 'Завершить сессии',
    'End all sessions?': 'Завершить все сессии?',
    'This signs {username} out of every device. They keep their password and can sign in again.':
      'Пользователь {username} будет разлогинен на всех устройствах. Пароль сохранится, вход снова возможен.',
    'Sessions ended': 'Сессии завершены',
    'Unable to end sessions': 'Не удалось завершить сессии',
    Disabled: 'Отключен',
    'Disabled only': 'Только отключенные',
    Edit: 'Редактировать',
    Enabled: 'Включено',
    'Enabled only': 'Только включенные',
    Failed: 'Ошибка',
    Filters: 'Фильтры',
    'Go back home': 'Вернуться на главную',
    Host: 'Хост',
    'Identity and password': 'Профиль и пароль',
    Interval: 'Интервал',
    Jobs: 'Задания',
    Language: 'Язык',
    'Language settings': 'Настройки языка',
    Light: 'Светлая',
    'Light theme': 'Светлая тема',
    'Latest activity': 'Последняя активность',
    Name: 'Имя',
    'Needs attention': 'Требует внимания',
    'New password': 'Новый пароль',
    'No agents found': 'Агенты не найдены',
    'No artifacts yet': 'Артефактов пока нет',
    'No jobs yet': 'Заданий пока нет',
    'No pending requests': 'Заявок нет',
    'No policies found': 'Политики не найдены',
    'No user accounts found': 'Пользователи не найдены',
    'No backup policies are available for the current filter.': 'По текущему фильтру политик резервного копирования нет.',
    Operator: 'Оператор',
    Overview: 'Обзор',
    Password: 'Пароль',
    Pending: 'Ожидает',
    'Pending Approvals': 'Заявки на подтверждение',
    Policies: 'Политики',
    Policy: 'Политика',
    'Policy types': 'Типы политик',
    'Protection mix': 'Структура защиты',
    'Read only': 'Только чтение',
    'Recent policies': 'Последние политики',
    'Recoverable backups': 'Восстанавливаемые копии',
    'Recorded runs': 'Записанные запуски',
    Reject: 'Отклонить',
    'Reject agent': 'Отклонить агента',
    'Reject pending agent': 'Отклонить заявку агента',
    Rejected: 'Отклонен',
    'Remember me on this device': 'Запомнить меня на этом устройстве',
    Role: 'Роль',
    'Role model': 'Ролевая модель',
    Running: 'Выполняется',
    'Run every': 'Запускать каждые',
    'Save changes': 'Сохранить изменения',
    'Save password': 'Сохранить пароль',
    'Search policies...': 'Поиск политик...',
    'Search or type a command...': 'Поиск или ввод команды…',
    'Filter by action...': 'Фильтр по действию…',
    Security: 'Безопасность',
    'Sign in': 'Войти',
    'Sign out': 'Выйти',
    Size: 'Размер',
    'Signing in...': 'Вход...',
    Stale: 'Устарел',
    Started: 'Запущено',
    Status: 'Статус',
    'Stored data': 'Сохраненные данные',
    'Success ratio': 'Доля успешных',
    Toggle: 'Переключить',
    Type: 'Тип',
    'Update password': 'Обновить пароль',
    'Updating...': 'Обновление...',
    Users: 'Пользователи',
    Username: 'Логин',
    Viewer: 'Наблюдатель',
    'View and manage backup schedules': 'Просмотр и управление расписаниями резервного копирования',
    'Welcome, {username}!': 'Добро пожаловать, {username}!',
    'Default password active — change it in Account settings.': 'Используется пароль по умолчанию — смените его в настройках аккаунта.',
    'Everything looks calm': 'Все спокойно',
    'No visible issues require operator attention right now.': 'Сейчас нет видимых проблем, требующих внимания оператора.',
    'RestoreMe keeps the operational view calm: agents, policies, recent jobs and recoverable artifacts in one place.': 'RestoreMe держит операционную картину под контролем: агенты, политики, последние задания и восстанавливаемые артефакты собраны в одном месте.',
    'Use your operator account to manage backup protection.': 'Войдите под учетной записью оператора, чтобы управлять защитой резервных копий.',
    'A focused workspace for agents, policies, backup jobs and recovery artifacts.': 'Рабочее пространство для агентов, политик, заданий резервного копирования и артефактов восстановления.',
    'Designed for quiet, deliberate backup operations.': 'Создано для спокойной и точной работы с резервными копиями.',
    'Access the console': 'Войти в консоль',
    'Access the workspace': 'Войти в рабочее пространство',
    'Unknown agent': 'Неизвестный агент',
    'Unknown policy': 'Неизвестная политика',
    'Unknown user': 'Неизвестный пользователь',
    'Signed in': 'Выполнен вход',
    'Password updated': 'Пароль обновлен',
    'Unable to update password': 'Не удалось обновить пароль',
    'Password must contain at least 8 characters': 'Пароль должен содержать минимум 8 символов',
    'Password is too long': 'Пароль слишком длинный',
    'Passwords do not match': 'Пароли не совпадают',
    'Current password is required': 'Введите текущий пароль',
    'Confirm the new password': 'Подтвердите новый пароль',
    'Username must contain at least 3 characters': 'Логин должен содержать минимум 3 символа',
    'Username is too long': 'Логин слишком длинный',
    'Name is required': 'Введите название',
    'Name is too long': 'Название слишком длинное',
    'Select an agent': 'Выберите агента',
    'Interval must be at least 1': 'Интервал должен быть не меньше 1',
    'Source path is required': 'Укажите исходный путь',
    'Database name is required': 'Укажите имя базы данных',
    'Host is required for MySQL dumps': 'Для дампов MySQL укажите хост',
    'Username is required': 'Введите логин',
    'Password is required': 'Введите пароль',
    'Sign in failed': 'Не удалось войти',
    Infrastructure: 'Инфраструктура',
    Registered: 'Зарегистрировано',
    'Online now': 'Сейчас онлайн',
    'Need review': 'Требуют проверки',
    Online: 'Онлайн',
    Offline: 'Офлайн',
    Filesystem: 'Файловая система',
    Protected: 'Защищено',
    'Ready to set up': 'Готово к настройке',
    'Needs connection': 'Требуется подключение',
    'Job outcomes': 'Результаты заданий',
    '{count} total': 'Всего: {count}',
    '{count} recorded': 'Записано: {count}',
    '{enabled}/{total} enabled': '{enabled}/{total} включено',
    '{offline} offline / {stale} stale': '{offline} офлайн / {stale} без свежего heartbeat',
    'API connection needs attention': 'Подключение к API требует внимания',
    'Some live data could not be loaded. Check backend availability.': 'Часть live-данных не загрузилась. Проверьте доступность backend.',
    'Review pending machines before they can run backup policies.': 'Проверьте новые машины, прежде чем разрешить им запуск политик.',
    'Open Jobs to inspect the latest unresolved failure.': 'Откройте раздел заданий, чтобы разобрать последнюю актуальную ошибку.',
    'Agents online': 'Агенты онлайн',
    'Running jobs': 'Задания в работе',
    'None yet': 'Пока нет',
    'Across all known policies': 'По всем известным политикам',
    'Completed jobs': 'Завершенные задания',
    'Backup activity will appear here after policies start running.': 'Активность появится здесь, когда политики начнут выполняться.',
    'Collapse sidebar': 'Свернуть меню',
    'Expand sidebar': 'Развернуть меню',
    'Toggle navigation': 'Переключить навигацию',
    'Close navigation': 'Закрыть навигацию',
    'Session expired. Please sign in again.': 'Сессия истекла. Войдите снова.',
    'Type {name} to confirm': 'Введите {name} для подтверждения',
    'Switch to light theme': 'Переключить на светлую тему',
    'Switch to dark theme': 'Переключить на темную тему',
    'Know your data is protected before you need it.': 'Будьте уверены в защите данных еще до того, как они понадобятся.',
    'Enter password': 'Введите пароль',
    'Review the active console identity and rotate your own password safely.': 'Проверьте активный профиль консоли и безопасно смените собственный пароль.',
    'Signed in to RestoreMe': 'Вход в RestoreMe выполнен',
    'Enter current password': 'Введите текущий пароль',
    'Choose a stronger password': 'Выберите более надежный пароль',
    'Repeat the new password': 'Повторите новый пароль',
    'Choose the interface language for this browser.': 'Выберите язык интерфейса для этого браузера.',
    'Documents every 15 minutes': 'Документы каждые 15 минут',
    'PostgreSQL dump': 'Дамп PostgreSQL',
    'MySQL dump': 'Дамп MySQL',
    'Accounting workstation': 'Рабочая станция бухгалтерии',
    'Interface preferences': 'Настройки интерфейса',
    'Tune the console to the way you read operational data.': 'Настройте консоль так, чтобы оперативные данные читались быстрее.',
    Appearance: 'Внешний вид',
    'Date and time format': 'Формат даты и времени',
    'Regional format': 'Региональный формат',
    'Compact format': 'Компактный формат',
    'Console status': 'Состояние консоли',
    'Data source': 'Источник данных',
    'Live API': 'Live API',
    'Local demo data': 'Локальные демо-данные',
    'Refresh cadence': 'Частота обновления',
    'Every 10 seconds in live mode': 'Каждые 10 секунд в live-режиме',
    'Manual while using demo data': 'Вручную при демо-данных',
    'Current language': 'Текущий язык',
    'Current theme': 'Текущая тема',
    'Session role': 'Роль сессии',
    'Choose how RestoreMe looks and formats operational timestamps on this device.': 'Выберите тему и формат времени для этого устройства.',
    'Data refresh': 'Обновление данных',
    'Auto-refresh cadence': 'Частота автообновления',
    'Choose how often live pages ask the API for fresh data.': 'Выберите, как часто live-страницы будут запрашивать свежие данные.',
    'Applies to dashboard, agents, approvals, policies, jobs, and backups.': 'Применяется к панели, агентам, подтверждениям, политикам, заданиям и копиям.',
    'Manual refresh only': 'Только вручную',
    'Every 5 seconds': 'Каждые 5 секунд',
    'Every 10 seconds': 'Каждые 10 секунд',
    'Every 30 seconds': 'Каждые 30 секунд',
    'Every minute': 'Каждую минуту',
    'Live data': 'Live-данные',
    'Demo data': 'Демо-данные',
    'Policy state updated': 'Состояние политики обновлено',
    'Unable to update policy': 'Не удалось обновить политику',
    'Create and manage backup schedules': 'Создавайте расписания резервного копирования и управляйте ими',
    'All policies': 'Все политики',
    enabled: 'включено',
    disabled: 'отключено',
    Path: 'Путь',
    State: 'Состояние',
    'Next Run': 'Следующий запуск',
    'N/A': 'Н/Д',
    'Adjust the filter or create the first backup policy.': 'Измените фильтр или создайте первую политику резервного копирования.',
    'Agent approved': 'Агент подтвержден',
    'Agent rejected': 'Агент отклонен',
    'Failed to approve agent': 'Не удалось подтвердить агента',
    'Failed to reject agent': 'Не удалось отклонить агента',
    'Agent ID': 'ID агента',
    OS: 'ОС',
    Version: 'Версия',
    Approve: 'Подтвердить',
    'Approve agent': 'Подтвердить агента',
    'Approve pending agent': 'Подтвердить заявку агента',
    'Approving...': 'Подтверждение...',
    'Rejecting...': 'Отклонение...',
    'All agents have been approved. New registrations will appear here.': 'Все агенты подтверждены. Новые регистрации появятся здесь.',
    'Review and approve new agent registration requests': 'Проверяйте новые заявки агентов и допускайте их к работе',
    'Assign a readable name before this machine becomes available for backup policies.': 'Задайте понятное имя, прежде чем машина станет доступна для политик.',
    'The agent will be told that this registration request was rejected and will stop waiting for approval.': 'Агент получит отказ по заявке и перестанет ждать подтверждения.',
    'This action keeps the machine out of backup policy assignment until it registers again under a pending request.': 'Машина не сможет получать политики, пока не зарегистрируется заново и не пройдет проверку.',
    'A live map of registered machines, their heartbeat health, and the protection policy coverage behind each one.': 'Живая карта зарегистрированных машин: состояние heartbeat и покрытие политиками защиты.',
    'Search by agent, machine, OS, status, or id...': 'Поиск по агенту, машине, ОС, статусу или id...',
    'Hide filters': 'Скрыть фильтры',
    'Show filters': 'Показать фильтры',
    active: 'активно',
    'All statuses': 'Все статусы',
    'Operating system': 'Операционная система',
    'All systems': 'Все системы',
    'Policy coverage': 'Покрытие политиками',
    'Any coverage': 'Любой вариант',
    'With policies': 'С политиками',
    'Without policies': 'Без политик',
    'Reset filters': 'Сбросить фильтры',
    Reset: 'Сбросить',
    Filtered: 'Отфильтровано',
    'Loading agents...': 'Загрузка агентов...',
    'Agents could not be loaded': 'Не удалось загрузить агентов',
    'Check the backend connection and retry this view.': 'Проверьте соединение с backend и повторите.',
    Retry: 'Повторить',
    'No agents match this search': 'По этому запросу агенты не найдены',
    'Adjust the search or reset filters to widen the result set.': 'Измените поиск или сбросьте фильтры, чтобы расширить выдачу.',
    'Approve pending machines or wait for an agent to register.': 'Подтвердите ожидающие машины или дождитесь регистрации агента.',
    'Machine details are not available yet': 'Данные машины пока недоступны',
    Unknown: 'Неизвестно',
    Heartbeat: 'Heartbeat',
    Never: 'Никогда',
    'Agent identifier': 'Идентификатор агента',
    Details: 'Детали',
    Close: 'Закрыть',
    Copied: 'Скопировано',
    'Copy command': 'Скопировать команду',
    'Could not copy. Select the command manually.': 'Не удалось скопировать. Выделите команду вручную.',
    'Could not generate install token.': 'Не удалось сгенерировать install-токен.',
    'Could not load the enrollment token.': 'Не удалось загрузить токен регистрации.',
    'Install new agent': 'Установить агента',
    'Install agent': 'Установить агента',
    'Generate a single-use install command. Run it on the machine you want to back up — the agent connects and shows up here automatically.':
      'Сгенерируйте одноразовую установочную команду. Запустите её на машине, которую нужно бэкапить — агент подключится и появится здесь автоматически.',
    'Run this command on the target machine. The token is single-use and expires shortly.':
      'Выполните команду на целевой машине. Токен одноразовый и скоро истечёт.',
    'Generate install command': 'Сгенерировать команду установки',
    'Generating...': 'Генерируем...',
    'Agent name (optional)': 'Имя агента (опционально)',
    'Leave empty to use the host machine name as the agent name.':
      'Оставьте пустым, чтобы использовать имя хоста.',
    'Expires in {minutes}m {seconds}s': 'Истекает через {minutes}м {seconds}с',
    'Expires in {seconds}s': 'Истекает через {seconds}с',
    'This install token has expired. Generate a new one to retry.':
      'Install-токен истёк. Сгенерируйте новый, чтобы продолжить.',
    Regenerate: 'Перевыпустить',
    'Waiting for agent to connect...': 'Ждём подключения агента...',
    'Connected: {name}': 'Подключён: {name}',
    'Run this command on the machine you want to back up. The agent will appear under Pending agents after enrollment.':
      'Выполните команду на машине, которую нужно бэкапить. Агент появится в разделе ожидающих после регистрации.',
    'Loading enrollment token...': 'Загружаем токен регистрации...',
    'Server URL is taken from this panel ({url}). To install against a different backend, edit the command before running it.':
      'URL берётся из текущей панели ({url}). Чтобы поставить агент на другой бэкенд, отредактируйте команду перед запуском.',
    'Manage policies': 'Управлять политиками',
    'Registered RestoreMe agent': 'Зарегистрированный агент RestoreMe',
    'Assigned policies': 'Назначенные политики',
    every: 'каждые',
    Next: 'Следующий запуск',
    'No policies are assigned to this agent yet.': 'Этому агенту пока не назначены политики.',
    'Policy updated': 'Политика обновлена',
    'Policy created': 'Политика создана',
    'Policy save failed': 'Не удалось сохранить политику',
    'Edit backup policy': 'Редактировать политику',
    'Choose what should be protected, how often it runs, and which agent owns the work.': 'Выберите объект защиты, частоту запуска и агента, который будет выполнять задачу.',
    'Saving...': 'Сохранение...',
    'Approve at least one agent before creating backup policies.': 'Перед созданием политик подтвердите хотя бы одного агента.',
    'Policy type': 'Тип политики',
    'Filesystem backup': 'Файловая копия',
    Minutes: 'Минуты',
    Hours: 'Часы',
    Days: 'Дни',
    'Enable scheduling immediately': 'Включить расписание сразу',
    Schedule: 'Расписание',
    'Fixed interval': 'Фиксированный интервал',
    'Cron schedule': 'Cron-расписание',
    Daily: 'Ежедневно',
    Weekly: 'Еженедельно',
    Monthly: 'Ежемесячно',
    'Custom cron': 'Произвольное выражение cron',
    'Run at': 'Время запуска',
    'Day of week': 'День недели',
    'Day of month': 'День месяца',
    'Cron expression': 'Cron-выражение',
    Timezone: 'Часовой пояс',
    'Compress database dumps (zstd)': 'Сжимать дампы базы данных (zstd)',
    'Only run within a time window': 'Запускать только в заданном окне времени',
    'Window start': 'Начало окна',
    'Window end': 'Конец окна',
    'Next:': 'Следующие запуски:',
    // Human-readable schedule summaries (shared/lib/schedule.ts)
    'Daily at {time}{tz}': 'Ежедневно в {time}{tz}',
    'Weekly on {weekday} at {time}{tz}': 'Еженедельно, {weekday} в {time}{tz}',
    'Monthly on day {day} at {time}{tz}': 'Ежемесячно, {day}-го в {time}{tz}',
    'Cron: {expression}{tz}': 'Cron: {expression}{tz}',
    'Every {duration}': 'Каждые {duration}',
    'Every {duration}, {start}–{end}{tz}': 'Каждые {duration}, {start}–{end}{tz}',
    'Timezone is required': 'Укажите часовой пояс',
    'Cron expression must have 5 fields': 'Cron-выражение должно содержать 5 полей',
    'Run time is required': 'Укажите время запуска',
    'Window start and end are required': 'Укажите начало и конец окна',
    'Window start and end must differ': 'Начало и конец окна должны отличаться',
    'Source path': 'Исходный путь',
    'Database name': 'Имя базы данных',
    Port: 'Порт',
    'Auth mode': 'Режим авторизации',
    'Integrated / local': 'Интегрированная / локальная',
    'Username + password': 'Логин + пароль',
    'Database password': 'Пароль базы данных',
    Execution: 'Выполнение',
    Refresh: 'Обновить',
    'Refresh data': 'Обновить данные',
    Live: 'В сети',
    'Last sync': 'Обновлено',
    'Live updates connected — changes appear instantly':
      'Живые обновления подключены — изменения появляются мгновенно',
    Source: 'Источник',
    Target: 'Назначение',
    Confirm: 'Подтверждение',
    'Restore to': 'Куда восстановить',
    'Original agent': 'Тот же агент',
    'Different agent': 'Другой агент',
    'In-place restore on the originating host.': 'Восстановление на исходном хосте.',
    'For cross-host recovery or migration.': 'Перенос на другой хост или миграция.',
    recommended: 'рекомендуется',
    advanced: 'продвинутый режим',
    'Originating agent': 'Исходный агент',
    'What this agent owns': 'Что относится к этому агенту',
    'Calculating impact…': 'Подсчитываем последствия…',
    '{policies} policies · {jobs} backups · {bytes} stored · {restores} restores':
      '{policies} политик · {jobs} бэкапов · {bytes} в хранилище · {restores} восстановлений',
    'Choose what should go with the agent. Items you keep stay visible as orphaned history rows.':
      'Выберите, что удалить вместе с агентом. Оставленное продолжит отображаться как «осиротевшая» история.',
    'Delete backup history': 'Удалить историю бэкапов',
    'Removes backup job rows and artifact records from the database.':
      'Удаляет записи о заданиях резервного копирования и артефактах из базы.',
    'Delete stored files from object storage': 'Удалить файлы в объектном хранилище',
    'Best-effort removal of MinIO objects. Disabled when backup history is kept.':
      'Best-effort удаление объектов MinIO. Отключено, если история бэкапов сохраняется.',
    'Delete restore history': 'Удалить историю восстановлений',
    'Removes restore job rows. Required if restores are still pending.':
      'Удаляет записи о восстановлениях. Обязательно, если есть незавершённые восстановления.',
    'Audit history for this agent is always preserved.':
      'История аудита по этому агенту сохраняется в любом случае.',
    deleted: 'удалено',
    'Agent (deleted)': 'Агент (удалён)',
    'Policy (deleted)': 'Политика (удалена)',
    'Total runs': 'Всего запусков',
    'Track backup runs as a timeline: what started, what finished, what failed, and where attention is needed.': 'Отслеживайте запуски резервного копирования: что началось, что завершилось, где возникла ошибка и что требует внимания.',
    'Search by job, policy, agent, status, or error...': 'Поиск по заданию, политике, агенту, статусу или ошибке...',
    'Search this page by job, policy, agent, or error...': 'Поиск на этой странице: задание, политика, агент, ошибка...',
    Sort: 'Сортировка',
    'Newest first': 'Сначала новые',
    'Oldest first': 'Сначала старые',
    'By status': 'По статусу',
    'Largest first': 'Сначала большие',
    'Smallest first': 'Сначала маленькие',
    'By name': 'По имени',
    'No matches on this page — flip pages or clear the search.':
      'На этой странице совпадений нет — листайте страницы или очистите поиск.',
    'No matches on this page — flip pages or clear the filters.':
      'На этой странице совпадений нет — листайте страницы или сбросьте фильтры.',
    pending: 'ожидает',
    running: 'выполняется',
    failed: 'ошибка',
    completed: 'завершено',
    'Loading jobs...': 'Загрузка заданий...',
    'Jobs could not be loaded': 'Не удалось загрузить задания',
    'Check the API container and retry the execution timeline.': 'Проверьте API-контейнер и обновите историю запусков.',
    'No jobs match these filters': 'По этим фильтрам заданий нет',
    'Clear the search or switch the status filter.': 'Очистите поиск или смените фильтр статуса.',
    'Execution history will appear here after policies run.': 'История запусков появится здесь после выполнения политик.',
    Duration: 'Длительность',
    'Running now': 'Выполняется сейчас',
    Recovery: 'Восстановление',
    'A clean recovery shelf for every completed backup: inspect type, age, retention, and download the exact artifact you need.': 'Витрина готовых резервных копий: тип, возраст, срок хранения и скачивание нужного артефакта.',
    'Stored size': 'Объем данных',
    Database: 'База данных',
    'Search by artifact, filename, type, job, or id...': 'Поиск по артефакту, файлу, типу, заданию или id...',
    all: 'все',
    'Loading artifacts...': 'Загрузка артефактов...',
    'Artifacts could not be loaded': 'Не удалось загрузить артефакты',
    'Check the backend and object storage containers, then retry this shelf.': 'Проверьте backend и объектное хранилище, затем обновите список.',
    'No artifacts match these filters': 'По этим фильтрам артефактов нет',
    'Clear the search or switch the artifact type.': 'Очистите поиск или смените тип артефакта.',
    'Successful backups will appear here as downloadable recovery artifacts.': 'Успешные резервные копии появятся здесь как артефакты для скачивания.',
    '{name} download started': 'Скачивание {name} началось',
    'Artifact download failed': 'Не удалось скачать артефакт',
    Expires: 'Истекает',
    Expired: 'Истекло',
    Expiring: 'Скоро истечет',
    'Unavailable soon': 'Скоро недоступно',
    Retained: 'Хранится',
    'This artifact is expired': 'Срок хранения артефакта истек',
    Download: 'Скачать',
    'Downloading...': 'Скачивание...',
    'User access': 'Доступ пользователей',
    'Only administrators can create users, rotate passwords and change access roles.': 'Только администраторы могут создавать пользователей, менять пароли и роли доступа.',
    'Sign in as an administrator to manage platform users.': 'Войдите как администратор, чтобы управлять пользователями платформы.',
    'Manage operator, viewer and administrator accounts without leaving the backup workspace.': 'Управляйте аккаунтами операторов, наблюдателей и администраторов прямо из рабочей области.',
    Accounts: 'Аккаунты',
    Current: 'Текущий',
    'Use Account to change your own password': 'Собственный пароль меняется в разделе аккаунта',
    Disable: 'Отключить',
    Enable: 'Включить',
    'User role updated': 'Роль пользователя обновлена',
    'Unable to update role': 'Не удалось обновить роль',
    'User status updated': 'Статус пользователя обновлен',
    'Unable to update status': 'Не удалось обновить статус',
    'Create the first operator, viewer or administrator account.': 'Создайте первый аккаунт оператора, наблюдателя или администратора.',
    'User created': 'Пользователь создан',
    'Unable to create user': 'Не удалось создать пользователя',
    'Add an operator, viewer or administrator account for RestoreMe.': 'Добавьте аккаунт оператора, наблюдателя или администратора RestoreMe.',
    'Creating...': 'Создание...',
    'User deleted': 'Пользователь удален',
    'Unable to delete user': 'Не удалось удалить пользователя',
    'Delete {username}. This removes their RestoreMe access.': 'Удалить {username}. Пользователь потеряет доступ к RestoreMe.',
    'Delete the selected user.': 'Удалить выбранного пользователя.',
    'Deleting...': 'Удаление...',
    'Use deletion for accounts that should no longer exist. For temporary suspension, disable the user instead.': 'Удаляйте только аккаунты, которые больше не нужны. Для временной блокировки лучше отключить пользователя.',
    'Set a new password for {username}.': 'Задайте новый пароль для {username}.',
    'Set a new password for the selected user.': 'Задайте новый пароль для выбранного пользователя.',
    Action: 'Действие',
    'Agent token revoked': 'Токен агента отозван',
    Apply: 'Применить',
    'Audit events appear here as administrators and agents act on the system.':
      'События аудита появятся здесь после действий администраторов и агентов в системе.',
    'Audit log': 'Журнал аудита',
    'Backend URL (as reachable from the agent machine)': 'URL бэкенда (как его видит машина агента)',
    'Backend URL used: {url}. To regenerate against a different host, click Regenerate and edit the field.':
      'Используется URL: {url}. Чтобы перевыпустить команду для другого хоста, нажмите «Перевыпустить» и отредактируйте поле.',
    Clear: 'Очистить',
    'Heads-up: this command targets localhost. Running it on a machine other than the backend host will fail. Regenerate with a LAN-reachable URL if you are installing on a different machine.':
      'Внимание: команда указывает на localhost. На любой машине, кроме самого бэкенда, установка не сработает. Перевыпустите команду с URL, доступным по локальной сети, если ставите агента на другую машину.',
    'No audit records found': 'Записи аудита не найдены',
    Page: 'Страница',
    Previous: 'Предыдущая',
    'Previous page': 'Предыдущая',
    'Next page': 'Следующая',
    shown: 'показано',
    'Queue a restore job on the originating agent': 'Поставить восстановление в очередь на агенте-источнике',
    'Queuing...': 'Добавление в очередь...',
    records: 'записей',
    Restore: 'Восстановить',
    'Restore job queued for {name}': 'Восстановление {name} поставлено в очередь',
    'Restore request failed': 'Не удалось запросить восстановление',
    Revoke: 'Отозвать',
    'Revoke agent token? The agent will need to re-enroll.':
      'Отозвать токен агента? Агенту придётся пройти регистрацию заново.',
    'Revoke agent token? The agent will need to re-enroll. The row stays in the list and history is preserved.':
      'Отозвать токен агента? Агенту придётся пройти регистрацию заново. Запись остаётся в списке, история сохраняется.',
    'Revokes the agent access token. The row stays in the list and history is preserved; the agent must re-enroll to continue working.':
      'Отзывает токен агента. Запись остаётся в списке, история сохраняется; чтобы работать дальше, агент должен пройти регистрацию заново.',
    'Permanently deletes the agent, its policies, jobs, artifacts, and restore history.':
      'Безвозвратно удаляет агента вместе с его политиками, заданиями, артефактами и историей восстановления.',
    'This permanently deletes the agent "{name}" and ALL of its backup jobs, artifacts, policies, and restore history. Stored backup files in object storage will be removed on a best-effort basis. This cannot be undone. Continue?':
      'Действие безвозвратно удалит агента «{name}» и ВСЕ его задания, артефакты, политики и историю восстановления. Файлы в объектном хранилище будут удалены best-effort. Отменить нельзя. Продолжить?',
    'Agent deleted': 'Агент удалён',
    'Unable to delete agent': 'Не удалось удалить агента',
    'Sign in as an administrator to view the audit log.':
      'Войдите как администратор, чтобы просмотреть журнал аудита.',
    System: 'Система',
    'The install script downloads the agent binary from this URL and the agent uses it for every API call thereafter.':
      'Скрипт установки скачивает бинарный файл агента с этого URL, и затем агент использует этот URL для всех запросов к API.',
    'This URL points at localhost. It will only work if you run the install command on the same machine as the backend. For a different host, replace it with a LAN-reachable hostname or IP.':
      'Этот URL указывает на localhost. Установка сработает только на той же машине, где запущен бэкенд. Для другого хоста замените его на имя или IP, доступные по сети.',
    'Trace of admin and agent lifecycle actions in the control plane.':
      'История действий администраторов и жизненного цикла агентов в управляющем слое.',
    'Unable to revoke agent': 'Не удалось отозвать токен агента',
    'Follow system': 'Как в системе',
    Preferences: 'Настройки',
    'Interface and data refresh': 'Интерфейс и обновление данных',
    'These settings live on this device and do not affect other operators.':
      'Эти настройки действуют только на этом устройстве и не влияют на других операторов.',
    'Storage and reliability': 'Хранилище и надёжность',
    'Aggregated trends from the selected lookback window.':
      'Сводные тренды за выбранный период.',
    'Storage growth': 'Рост хранилища',
    '+{size} added in this window': 'Добавлено {size} за период',
    'No new bytes recorded in this window.': 'Новые данные за период не добавлялись.',
    'No storage data yet': 'Пока нет данных по хранилищу',
    'Storage growth will appear once artifacts start landing.':
      'Рост хранилища появится после первых артефактов.',
    'Top failing policies': 'Чаще всего падают',
    'Policies with the most failed runs in this window.':
      'Политики с наибольшим числом провальных запусков за период.',
    Failures: 'Сбои',
    'No failures recorded': 'Сбоев не было',
    'Every policy completed cleanly in this window.':
      'Все политики отработали без ошибок за этот период.',
    'Could not load metrics': 'Не удалось загрузить метрики',
    'Backend did not return the dashboard aggregation. Check connectivity.':
      'Бэкенд не вернул сводные данные. Проверьте подключение.',
    Period: 'Период',
    '7 days': '7 дней',
    '30 days': '30 дней',
    '90 days': '90 дней',
    Notifications: 'Уведомления',
    'Notification channels': 'Каналы уведомлений',
    'Add channel': 'Добавить канал',
    'Add notification channel': 'Добавить канал уведомлений',
    'Edit notification channel': 'Изменить канал уведомлений',
    'Delete notification channel': 'Удалить канал уведомлений',
    'Delete channel': 'Удалить канал',
    'Test channel': 'Проверить канал',
    'Channel name': 'Название канала',
    'Channel type': 'Тип канала',
    'Channel name is required': 'Название канала обязательно',
    'Channel type cannot be changed after creation.':
      'Тип канала нельзя изменить после создания.',
    'Channels receive alerts about backup failures and agent health changes.':
      'Каналы получают уведомления о сбоях резервных копий и состоянии агентов.',
    'Send backup, restore and agent-health alerts to Telegram, Slack, Discord or a custom webhook.':
      'Отправляйте уведомления о бэкапах, восстановлении и состоянии агентов в Telegram, Slack, Discord или произвольный webhook.',
    'Only administrators can configure backup notification destinations.':
      'Только администраторы могут настраивать каналы уведомлений.',
    'Sign in as an administrator to manage notification channels.':
      'Войдите как администратор, чтобы управлять каналами уведомлений.',
    'No notification channels yet': 'Каналов уведомлений пока нет',
    'Add a destination so RestoreMe can let you know when something needs attention.':
      'Добавьте канал, чтобы RestoreMe сообщал, когда что-то требует внимания.',
    'Subscribed events': 'Подписки на события',
    'Subscribed to every event': 'Подписан на все события',
    'Created {date}': 'Создан {date}',
    'Enabled (delivers notifications)': 'Включен (отправляет уведомления)',
    'Fill out the channel-specific fields': 'Заполните поля, специфичные для канала',
    'Leave blank to keep the existing secret.':
      'Оставьте пустым, чтобы сохранить текущий секрет.',
    'Talk to @BotFather to create a bot, then grab the chat id via @userinfobot.':
      'Создайте бота через @BotFather, затем получите chat id через @userinfobot.',
    'Paste the incoming-webhook URL from your Slack app configuration.':
      'Вставьте URL incoming-webhook из настроек Slack-приложения.',
    'Paste the webhook URL from the target Discord channel settings.':
      'Вставьте webhook URL из настроек целевого канала Discord.',
    'Generic HMAC-signed JSON webhook. Optionally set a shared secret.':
      'Произвольный JSON webhook с HMAC-подписью. Можно задать общий секрет.',
    'Notification channel created': 'Канал уведомлений создан',
    'Notification channel updated': 'Канал уведомлений обновлен',
    'Notification channel deleted': 'Канал уведомлений удален',
    'Unable to save notification channel': 'Не удалось сохранить канал уведомлений',
    'Unable to delete notification channel': 'Не удалось удалить канал уведомлений',
    'Test message delivered': 'Тестовое сообщение отправлено',
    'Delivery failed': 'Доставка не удалась',
    'Sending...': 'Отправка...',
    "Delete '{name}'? Notifications will stop reaching this destination immediately.":
      "Удалить '{name}'? Уведомления сразу перестанут приходить в этот канал.",
    'Existing audit log entries for past deliveries are preserved.':
      'Прошлые записи аудита по доставкам сохраняются.',
    Telegram: 'Telegram',
    Slack: 'Slack',
    Discord: 'Discord',
    Webhook: 'Webhook',
    'Backup failed': 'Бэкап провален',
    'Restore failed': 'Восстановление провалено',
    'Backup completed': 'Бэкап завершен',
    'Agent offline': 'Агент офлайн',
    'Agent back online': 'Агент снова онлайн',
    'Retention cleanup': 'Очистка по сроку хранения',
    'Keep last N backups': 'Хранить последние N копий',
    'Max total size (GB)': 'Лимит размера (ГБ)',

    // First-run + onboarding (modal & floating widget)
    'Welcome to RestoreMe': 'Добро пожаловать в RestoreMe',
    'Complete these steps to protect your first machine.': 'Пройдите шаги, чтобы защитить первую машину.',
    'Protect your first machine in 3 steps': 'Защитим первую машину за 3 шага',
    'Polling for new agents': 'Ждём подключения новых агентов',
    Done: 'Готово',
    Locked: 'Заблокировано',
    'Get started': 'Начать',
    'Later': 'Позже',
    'Product tour': 'Тур по продукту',
    'Setup': 'Настройка',
    'All set': 'Готово',
    'Step {current} of {total}': 'Шаг {current} из {total}',
    'Setup complete': 'Настройка завершена',
    'Show setup checklist': 'Показать чек-лист настройки',
    'Hide setup checklist': 'Свернуть чек-лист настройки',
    'Continue setup': 'Продолжить настройку',
    'Install your first agent': 'Установите первого агента',
    'Deploy the RestoreMe agent on a machine you want to protect.': 'Установите агента RestoreMe на машину, которую нужно защищать.',
    'Approve the pending request': 'Подтвердите заявку',
    'Once installed, the agent appears here for review. Approve it to activate.': 'После установки агент появится здесь для проверки. Подтвердите его, чтобы активировать.',
    'Create your first backup policy': 'Создайте первую политику',
    'Define what to back up, where to store it, and how often.': 'Опишите, что копировать, куда складывать и как часто.',
    'Change your default password': 'Смените пароль по умолчанию',
    'Your account uses a default password. Set a personal one to secure access.': 'Аккаунт использует пароль по умолчанию. Задайте свой, чтобы защитить доступ.',

    // Dashboard hero / sparkline
    'Last backup': 'Последняя копия',
    '7-day jobs': 'Задания за 7 дней',
    total: 'всего',
    'quick actions': 'быстрые действия',

    // Density toggle
    Comfy: 'Просторно',
    Compact: 'Компактно',
    Density: 'Плотность',

    // Generic CTAs and statuses
    Open: 'Открыть',
    'View all': 'Все',

    // Dashboard empty / error split
    'Backup trend is empty': 'Пока нечего показать на графике',
    'Once you create a policy and the first job runs, the activity chart fills up here.': 'Как только появится политика и пройдёт первый запуск, здесь нарисуется график активности.',
    'Could not load dashboard': 'Не удалось загрузить дашборд',
    'The backend is unreachable. Check connectivity and retry.': 'Бэкенд недоступен. Проверьте подключение и попробуйте снова.',

    // Onboarding — personal password step
    'Set a personal password': 'Задайте личный пароль',
    'Replace the default password assigned at account creation.': 'Замените пароль по умолчанию, выданный при создании аккаунта.',
    'Set password': 'Задать пароль',

    // Policies — auto-disable after repeated failures
    'Auto-disabled': 'Отключена автоматически',
    'Last error': 'Последняя ошибка',
    'Re-enable': 'Включить снова',
  },
}

const pluralDictionaries: Record<Language, Record<string, Partial<Record<PluralCategory, string>>>> = {
  en: {
    '{count} artifacts': { one: '{count} artifact', other: '{count} artifacts' },
    '{count} policies': { one: '{count} policy', other: '{count} policies' },
    '{count} waiting': { one: '{count} waiting', other: '{count} waiting' },
    '{count} online': { one: '{count} online', other: '{count} online' },
    '{count} offline': { one: '{count} offline', other: '{count} offline' },
    '{count} agent requests waiting': {
      one: '{count} agent request waiting',
      other: '{count} agent requests waiting',
    },
    '{count} agents not fully healthy': {
      one: '{count} agent not fully healthy',
      other: '{count} agents not fully healthy',
    },
    '{count} active backup issues': {
      one: '{count} active backup issue',
      other: '{count} active backup issues',
    },
    '{count} event(s) subscribed': {
      one: '{count} event subscribed',
      other: '{count} events subscribed',
    },
    '{count} pending or running restore job(s) reference this agent. Enable "Delete restore history" to continue.': {
      one: '{count} pending or running restore job references this agent. Enable "Delete restore history" to continue.',
      other: '{count} pending or running restore jobs reference this agent. Enable "Delete restore history" to continue.',
    },
    'Disabled after {count} failures': {
      one: 'Disabled after {count} failure',
      other: 'Disabled after {count} failures',
    },
    '{done} of {total} steps': { one: '{done} of {total} step', other: '{done} of {total} steps' },
    'Showing {shown} of {total} agents': {
      one: 'Showing {shown} of {total} agent',
      other: 'Showing {shown} of {total} agents',
    },
  },
  ru: {
    '{count} artifacts': { one: '{count} копия', few: '{count} копии', many: '{count} копий', other: '{count} копий' },
    '{count} policies': { one: '{count} политика', few: '{count} политики', many: '{count} политик', other: '{count} политик' },
    '{count} waiting': { one: 'В ожидании: {count}', few: 'В ожидании: {count}', many: 'В ожидании: {count}', other: 'В ожидании: {count}' },
    '{count} online': { one: 'Онлайн: {count}', few: 'Онлайн: {count}', many: 'Онлайн: {count}', other: 'Онлайн: {count}' },
    '{count} offline': { one: 'Офлайн: {count}', few: 'Офлайн: {count}', many: 'Офлайн: {count}', other: 'Офлайн: {count}' },
    '{count} agent requests waiting': {
      one: 'Заявка агента на проверке: {count}',
      few: 'Заявки агентов на проверке: {count}',
      many: 'Заявок агентов на проверке: {count}',
      other: 'Заявок агентов на проверке: {count}',
    },
    '{count} agents not fully healthy': {
      one: '{count} агент не в порядке',
      few: '{count} агента не в порядке',
      many: '{count} агентов не в порядке',
      other: '{count} агентов не в порядке',
    },
    '{count} active backup issues': {
      one: '{count} активная проблема с резервным копированием',
      few: '{count} активные проблемы с резервным копированием',
      many: '{count} активных проблем с резервным копированием',
      other: '{count} активных проблем с резервным копированием',
    },
    '{count} event(s) subscribed': {
      one: 'Подписан на {count} событие',
      few: 'Подписан на {count} события',
      many: 'Подписан на {count} событий',
      other: 'Подписан на {count} событий',
    },
    '{count} pending or running restore job(s) reference this agent. Enable "Delete restore history" to continue.': {
      one: 'Незавершённых/выполняющихся восстановлений: {count}. Включите «Удалить историю восстановлений», чтобы продолжить.',
      few: 'Незавершённых/выполняющихся восстановлений: {count}. Включите «Удалить историю восстановлений», чтобы продолжить.',
      many: 'Незавершённых/выполняющихся восстановлений: {count}. Включите «Удалить историю восстановлений», чтобы продолжить.',
      other: 'Незавершённых/выполняющихся восстановлений: {count}. Включите «Удалить историю восстановлений», чтобы продолжить.',
    },
    'Disabled after {count} failures': {
      one: 'Отключена после {count} ошибки подряд',
      few: 'Отключена после {count} ошибок подряд',
      many: 'Отключена после {count} ошибок подряд',
      other: 'Отключена после {count} ошибок подряд',
    },
    '{done} of {total} steps': {
      one: '{done} из {total} шага',
      few: '{done} из {total} шагов',
      many: '{done} из {total} шагов',
      other: '{done} из {total} шагов',
    },
    'Showing {shown} of {total} agents': {
      one: 'Показано {shown} из {total} агента',
      few: 'Показано {shown} из {total} агентов',
      many: 'Показано {shown} из {total} агентов',
      other: 'Показано {shown} из {total} агентов',
    },
  },
}

const languageLabels: Record<Language, string> = {
  en: 'English',
  ru: 'Русский',
}

function normalizeLanguage(value: string | null): Language {
  return value === 'ru' ? 'ru' : 'en'
}

function normalizeDateStyle(value: string | null): DateStyle {
  return value === 'compact' ? 'compact' : 'regional'
}

function normalizeRefreshInterval(value: string | null): RefreshInterval {
  return value === 'manual' || value === '5s' || value === '30s' || value === '60s' ? value : '10s'
}

export function getStoredLanguage(): Language {
  if (typeof window === 'undefined') {
    return 'en'
  }

  return normalizeLanguage(window.localStorage.getItem(storageKey))
}

export function getStoredDateStyle(): DateStyle {
  if (typeof window === 'undefined') {
    return 'regional'
  }

  return normalizeDateStyle(window.localStorage.getItem(dateStyleStorageKey))
}

export function getStoredRefreshInterval(): RefreshInterval {
  if (typeof window === 'undefined') {
    return '10s'
  }

  return normalizeRefreshInterval(window.localStorage.getItem(refreshIntervalStorageKey))
}

export function getRefreshIntervalMs(refreshInterval = getStoredRefreshInterval()): number | false {
  switch (refreshInterval) {
    case 'manual':
      return false
    case '5s':
      return 5_000
    case '30s':
      return 30_000
    case '60s':
      return 60_000
    default:
      return 10_000
  }
}

export function getCurrentLocaleCode() {
  return getStoredLanguage() === 'ru' ? 'ru' : 'en-US'
}

type I18nContextValue = {
  language: Language
  languageLabel: string
  dateStyle: DateStyle
  refreshInterval: RefreshInterval
  refreshIntervalMs: number | false
  setDateStyle: (dateStyle: DateStyle) => void
  setLanguage: (language: Language) => void
  setRefreshInterval: (refreshInterval: RefreshInterval) => void
  t: (key: string, params?: Record<string, string | number>) => string
  tp: (key: string, count: number, params?: Record<string, string | number>) => string
}

const I18nContext = createContext<I18nContextValue | null>(null)

export function interpolate(value: string, params?: Record<string, string | number>) {
  if (!params) {
    return value
  }

  return Object.entries(params).reduce(
    (text, [key, replacement]) => text.split(`{${key}}`).join(String(replacement)),
    value,
  )
}

export function I18nProvider({ children }: PropsWithChildren) {
  const [language, setLanguageState] = useState<Language>(() => getStoredLanguage())
  const [dateStyle, setDateStyleState] = useState<DateStyle>(() => getStoredDateStyle())
  const [refreshInterval, setRefreshIntervalState] = useState<RefreshInterval>(() => getStoredRefreshInterval())

  useEffect(() => {
    document.documentElement.lang = language
    window.localStorage.setItem(storageKey, language)
  }, [language])

  useEffect(() => {
    window.localStorage.setItem(dateStyleStorageKey, dateStyle)
  }, [dateStyle])

  useEffect(() => {
    window.localStorage.setItem(refreshIntervalStorageKey, refreshInterval)
  }, [refreshInterval])

  const value = useMemo<I18nContextValue>(() => ({
    language,
    languageLabel: languageLabels[language],
    dateStyle,
    refreshInterval,
    refreshIntervalMs: getRefreshIntervalMs(refreshInterval),
    setDateStyle: setDateStyleState,
    setLanguage: setLanguageState,
    setRefreshInterval: setRefreshIntervalState,
    t: (key, params) => interpolate(dictionaries[language][key] ?? key, params),
    tp: (key, count, params) => {
      const category = selectPlural(language === 'ru' ? 'ru' : 'en', count)
      const forms = pluralDictionaries[language][key]
      const template = forms?.[category] ?? forms?.other ?? key
      return interpolate(template, params)
    },
  }), [dateStyle, language, refreshInterval])

  return <I18nContext.Provider value={value}>{children}</I18nContext.Provider>
}

export function useI18n() {
  const value = useContext(I18nContext)

  if (!value) {
    throw new Error('useI18n must be used within I18nProvider')
  }

  return value
}

export function formatRoleLabel(role: string | undefined, t: (key: string) => string) {
  switch (role) {
    case 'admin':
      return t('Admin')
    case 'operator':
      return t('Operator')
    default:
      return t('Viewer')
  }
}

export const availableLanguages: { value: Language; label: string }[] = [
  { value: 'en', label: languageLabels.en },
  { value: 'ru', label: languageLabels.ru },
]

export const availableRefreshIntervals: { value: RefreshInterval; label: string }[] = [
  { value: 'manual', label: 'Manual refresh only' },
  { value: '5s', label: 'Every 5 seconds' },
  { value: '10s', label: 'Every 10 seconds' },
  { value: '30s', label: 'Every 30 seconds' },
  { value: '60s', label: 'Every minute' },
]
