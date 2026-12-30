# Контракти HTTP API

У режимі Development відкрийте Swagger UI за адресою `/swagger/index.html` або `GET /openapi/v1.json` на сервері API. Для інтеграції з редактором та грою використовуйте маршрути з префіксом `/api`. Старі маршрути мають власні DTO. Докладні приклади й умови доступу наведено за посиланнями в розділах.

- JSON використовує camelCase. Ідентифікатори в дужках замінюйте на UUID, крім `mode` і `command`. У таблицях наведені поля тіла, включно з необов’язковими. Параметри після `?` передаються в рядку запиту. «Сторінка» означає `page` від 1 до 1 000 000 і `pageSize` від 1 до 100, за замовчуванням 1 і 25. Типова відповідь містить `items`, `total`, `pageNumber`, `pageSize`. Пошук і сортування доступні лише там, де їх підтримує конкретний список.
- Браузер зберігає cookie. Перед змінами отримайте `token` із `GET /api/auth/csrf` та надішліть його в `X-CSRF-Token`. Це стосується й гостей. Після зміни сеансу отримайте новий токен. Для спроби додатково потрібні заголовки з [PLAY.md](PLAY.md).
- 201 означає створення ресурсу, 202 означає прийняття запиту, 204 має порожнє тіло. Для 302 браузер переходить за адресою з `Location`. Завантаження зображень використовує `multipart/form-data`. Бібліотека, каталог і обидва режими гри повертають `image/webp` або `image/png` за фактичним форматом зображення.
- Окремий [службовий виклик](CLEANUP.md) `POST /api/internal/cleanup` потребує `X-Cleanup-Secret` замість браузерної авторизації. Повертає 202, 404 за відсутності конфігурації, 401 при невірному секреті або 409 під час іншого запуску. Канал подій SignalR описано в [LIVE.md](LIVE.md).

## Підключення браузера

1. Браузер звертається до `/api/*` на HTTPS-адресі сайту. Проксі передає метод, шлях, тіло, `Cookie`, усі `Set-Cookie`, заголовки CSRF і спроби. Збережіть `Location` та правила кешування. Не кешуйте приватні відповіді на проксі. Для локальної інтеграції використовуйте ту ж схему з HTTPS-проксі до API.
2. Отримайте CSRF, виконайте вхід і перевірте поле `next` за [контрактом акаунтів](ACCOUNTS.md). Після кожної зміни сеансу оновіть CSRF. Для Google відправте звичайну POST-форму з [полем перевірки](https://learn.microsoft.com/en-us/aspnet/core/security/anti-request-forgery?view=aspnetcore-10.0) `__RequestVerificationToken`. Значення `Google__PublicOrigin` має збігатися з адресою сайту, де браузер отримує cookie. Проксі також передає `/api/signin-google`. Після повернення `/api/auth/google/result` віддає JSON. Завершення входу потребує окремого POST.
3. Для [SignalR](LIVE.md) отримуйте короткочасний дозвіл через `/api`, а WSS відкривайте напряму до API без міжсайтових cookie. У `Cors__AllowedOrigins__0` вкажіть точний HTTPS origin сайту без шляху й кінцевої косої риски. HTTP дозволено лише для loopback. Список не надає права на міжсайтові запити з cookie.
4. За TLS-проксі вкажіть у `Proxy__KnownProxies__0` IP безпосереднього проксі. Він має замінювати вхідні `X-Forwarded-For` і `X-Forwarded-Proto`. API довіряє одному переходу. На всіх проксі виключіть із журналів рядок запиту, cookie, тіла та заголовки авторизації. Це стосується і callback Google, і [підключення SignalR](https://learn.microsoft.com/en-us/aspnet/core/signalr/security?view=aspnetcore-10.0).

Для Google зареєструйте [точний URL повернення](https://developers.google.com/identity/protocols/oauth2/web-server) з маршрутом `/api/signin-google`. Стандартний порт HTTPS у URL пропускається, інші порти зберігаються.

## Готовність сервісу

Операційна перевірка `GET /health/ready` виконується безпосередньо на API до обробки сеансу. Вона повертає порожню відповідь без cookie і кешування. Статус 200 означає, що PostgreSQL відповіла й платформа приймає запити. За технічної перерви, відсутності налаштувань або недоступності БД очікуйте 503. Через 3 секунди сервер скасовує запит до бази. Перевірка не тестує зовнішні інтеграції. Не використовуйте її для автоматичного перезапуску процесу під час технічної перерви.

## Обробка запиту

Контролер зв’язує HTTP-параметри з DTO. Для запитів читання він використовує інтерфейси Application. Команди зміни даних проходять через MediatR і `ValidationBehaviour`. Фільтр DTO пропускає готові команди MediatR. Формат полів перевіряють валідатори, а права, актуальність версії та доступні ліміти перевіряються під час виконання операції. Сеанси, OAuth, cookie, файли та SignalR мають окремі транспортні механізми.

OpenAPI також показує обов’язкові заголовки браузера й типові помилки доступу. Після зміни API оновіть відповідний рядок таблиці. `ApiContractTests` порівнює маршрути контролерів та їхні успішні статуси зі згенерованим OpenAPI. Тіла запитів і відповідей перевіряються в інтеграційних сценаріях.

## Помилки

Спочатку перевіряйте HTTP-статус і тип вмісту. У відповідях `application/problem+json` є `status` і `title`. Помилки валідації містять `errors` зі списком повідомлень для кожного поля. У перевірках команд і DTO назви полів можуть бути в PascalCase. Для публікації можливі шляхи до окремих запитань. Приклад для непідтвердженої публікації, без службових полів

```json
{"status":400,"errors":{"ConfirmPublic":["Explicitly confirm public access."]}}
```

| Статус | Дія клієнта |
| --- | --- |
| 400 | Перевірити запит, помилки полів і CSRF. Відхилення CSRF може не містити переліку полів. |
| 401, 403 | Перевірити сеанс, другий фактор та права. Відповідь може бути без тіла. |
| 404 | Ресурс відсутній або недоступний цьому користувачу. |
| 409 | Перечитати стан перед повторною зміною. Для зайнятого нікнейма після підтвердження пошти окрема JSON-відповідь містить `error: "nickname_taken"`, `requestId` і `continuation`. |
| 413, 415 | Перевірити розмір HTTP-запиту та формат тіла. Перевищення обмеження самого файла також може дати 400. |
| 429 | Дочекатися відновлення ліміту запитів. |
| 503 | Сервіс тимчасово недоступний, діє технічна перерва або досягнуто ліміту читання сховища для нової гри. |

## [Акаунти та Google](ACCOUNTS.md)

| Метод і маршрут | Дані запиту | Успіх |
| --- | --- | --- |
| `POST /api/auth/nickname-suggestion` | firstName | 200 |
| `PUT /api/auth/me` | firstName, lastName, nickname, profileType, avatar? (0–3) | 204 |
| `POST /api/auth/me/email` | newEmail, proof | 202 |
| `POST /api/auth/me/email/confirm` | requestId, oldCode, newCode | 204 |
| `GET /api/auth/me/deletion` | — | 200 |
| `POST /api/auth/me/delete` | confirm, proof | 204 |
| `POST /api/auth/restore` | email, proof | 204 |
| `GET /api/auth/csrf` | — | 200 |
| `POST /api/auth/register` | email, password, firstName, lastName, nickname, profileType | 202 |
| `POST /api/auth/verify-email` | requestId, code / continuation + nickname, password для запрошення | 204 |
| `POST /api/auth/forgot-password` | email | 202 |
| `POST /api/auth/reset-password` | requestId, code, password | 204 |
| `POST /api/auth/login` | email, password | 200 |
| `POST /api/auth/2fa/setup` | — | 200 |
| `POST /api/auth/2fa/enable` | code, recovery | 200 |
| `POST /api/auth/2fa` | code, recovery | 200 |
| `POST /api/auth/2fa/disable` | code, recovery | 204 |
| `GET /api/auth/me` | — | 200 |
| `GET /api/auth/session` | Профіль повного сеансу або 204 для гостя та незавершеної 2FA | 200, 204 |
| `POST /api/auth/logout` | — | 204 |
| `POST /api/auth/logout-all` | — | 204 |
| `POST /api/auth/google/start/{mode}` | — | 302 |
| `GET /api/auth/google/result` | — | 200 |
| `POST /api/auth/google/password` | password | 204 |
| `POST /api/auth/google/unlink` | password | 204 |
| `POST /api/auth/google/complete` | профіль для register, інакше без тіла | 200, 204 |

## [Адміністрування](ADMIN.md)

| Метод і маршрут | Дані запиту | Успіх |
| --- | --- | --- |
| `GET /api/admin/analytics` | ? period, from, to | 200 |
| `GET /api/admin/analytics/online` | — | 200 |
| `GET /api/admin/monitoring` | — | 200 |
| `GET /api/admin/overview` | — | 200 |
| `GET /api/admin/live-games` | ? сторінка | 200 |
| `GET /api/admin/quizzes` | ? сторінка, ownerId, status | 200 |
| `GET /api/admin/categories` | ? сторінка, used | 200 |
| `GET /api/admin/audit` | ? сторінка, actorId, targetId | 200 |
| `GET /api/admin/settings` | — | 200 |
| `PUT /api/admin/settings` | defaults, adminMaximum, concurrentGames, invitationDays, detailRetentionDays, registrationEnabled, maintenance, loginAttempts, lockoutMinutes | 204 |
| `POST /api/admin/users` | email, profile | 202 |
| `GET /api/admin/users` | ? сторінка, role, status | 200 |
| `GET /api/admin/users/{id}` | — | 200 |
| `PUT /api/admin/users/{id}` | firstName, lastName, nickname, profileType | 204 |
| `POST /api/admin/users/{id}/block` | reason, includeQuizzes, days / until / permanent | 204 |
| `POST /api/admin/users/{id}/unblock` | — | 204 |
| `DELETE /api/admin/users/{id}` | — | 204 |
| `POST /api/admin/users/{id}/restore` | — | 204 |
| `PUT /api/admin/users/{id}/limits` | quizLimit, questionLimit, storageMb, playerLimit | 204 |
| `DELETE /api/admin/users/{id}/limits` | — | 204 |
| `GET /api/admin/users/{id}/role` | — | 200 |
| `PUT /api/admin/users/{id}/role` | role | 204 |
| `GET /api/avatars` | ? сторінка, kind | 200 |
| `GET /api/admin/avatars` | ? сторінка, kind | 200 |
| `POST /api/admin/avatars` | kind, name, assetKey, enabled | 201 |
| `PUT /api/admin/avatars/{id}` | kind, name, assetKey, enabled | 204 |
| `DELETE /api/admin/avatars/{id}` | — | 204 |
| `POST /api/category-proposals` | name | 201 |
| `GET /api/category-proposals` | ? сторінка, status | 200 |
| `GET /api/admin/category-proposals` | ? сторінка, status | 200 |
| `POST /api/admin/category-proposals/{id}/review` | decision, categoryId, reason | 204 |
| `POST /api/reports` | reason, comment, quizId / userId | 201 |
| `GET /api/admin/reports` | ? сторінка, closed | 200 |
| `POST /api/admin/reports/{id}/decision` | action, reason, block | 204 |
| `POST /api/admin/quizzes/{id}/moderate` | action, reason, block | 204 |
| `POST /api/quizzes/{id}/review` | — | 204 |
| `DELETE /api/quizzes/{id}/review` | — | 204 |
| `GET /api/notifications` | ? сторінка | 200 |
| `GET /api/notifications/unread-count` | — | 200 |
| `POST /api/notifications/{id}/read` | — | 204 |
| `POST /api/notifications/read-all` | — | 204 |

## [Редактор і сховище](EDITOR.md)

| Метод і маршрут | Дані запиту | Успіх |
| --- | --- | --- |
| `POST /api/quizzes` | title, description, categoryIds, cover, defaults, questions | 201 |
| `GET /api/quizzes/{id}/draft` | — | 200 |
| `PUT /api/quizzes/{id}/draft` | revision, document | 200 |
| `POST /api/quizzes/{id}/publish` | revision, visibility, allowCopy, confirmPublic | 200 |
| `GET /api/quizzes/{id}/versions` | — | 200 |
| `GET /api/quizzes/{id}/preview` | ? questionId | 200 |
| `POST /api/quizzes/{id}/preview/answer` | revision, questionId, answer, elapsedMs, game | 200 |
| `GET /api/quizzes/{id}/duplicate-preview` | — | 200 |
| `POST /api/quizzes/{id}/duplicate` | versionId, questionIds | 201 |
| `GET /api/quizzes/mine` | ? сторінка, deleted | 200 |
| `PUT /api/quizzes/{id}/bookmark` | — | 204 |
| `DELETE /api/quizzes/{id}/bookmark` | — | 204 |
| `GET /api/quizzes` | ? сторінка, categoryId, minMinutes, maxMinutes, untimed, saved, quizId | 200 |
| `GET /api/quizzes/{id}` | — | 200 |
| `DELETE /api/quizzes/{id}` | — | 204 |
| `POST /api/quizzes/{id}/restore` | — | 204 |
| `DELETE /api/quizzes/{id}/permanent` | — | 204 |
| `GET /api/media` | ? сторінка | 200 |
| `POST /api/media` | multipart file, без втрат за замовчуванням, `?lossless=false` дозволяє зменшити якість і розміри | 201 |
| `POST /api/media/import/{imageId}` | без втрат за замовчуванням, `?lossless=false` дозволяє зменшити якість і розміри | 200 |
| `GET /api/media/{id}` | — | 200 |
| `GET /api/quizzes/{quizId}/media/{id}` | Необов’язковий заголовок `If-None-Match` | 200, 304 |
| `DELETE /api/media/{id}` | — | 204 |
| `POST /api/media/cleanup` | — | 200 |
| `GET /api/admin/storage` | — | 200 |

## [Проходження та звіти](PLAY.md)

| Метод і маршрут | Дані запиту | Успіх |
| --- | --- | --- |
| `POST /api/quizzes/{id}/runs` | rules, closesAt, live · ? check | 200 |
| `PUT /api/quizzes/{id}/rules` | rules · ? check | 200 |
| `POST /api/quizzes/{id}/polls/{questionId}/close` | closesAt | 204 |
| `GET /api/runs/{id}/state` | — | 200 |
| `POST /api/runs/{id}/rotate-invitation` | — | 200 |
| `POST /api/runs/{id}/close` | — | 200 |
| `POST /api/admin/runs/{id}/stop` | — | 200 |
| `POST /api/runs/{id}/participants/{participant}/extra-attempts` | count | 204 |
| `GET /api/quizzes/{id}/rules` | — | 200 |
| `POST /api/runs/join` | code / key, name, avatar | 200 |
| `POST /api/quizzes/{id}/attempts` | requestId, tabId, versionId, key, name | 200 |
| `POST /api/runs/{id}/attempts` | requestId, tabId, versionId, key, name | 200 |
| `GET /api/attempts/{id}/current` | — | 200 |
| `GET /api/attempts/{id}/questions/{questionId}` | — | 200 |
| `POST /api/attempts/{id}/heartbeat` | — | 200 |
| `POST /api/attempts/{id}/take-over` | — | 200 |
| `POST /api/attempts/{id}/answers` | questionId, requestId, revision, answer, confirm | 200 |
| `POST /api/attempts/{id}/finish` | confirm | 200 |
| `GET /api/attempts/{id}/media/{file}` | Необов’язковий заголовок `If-None-Match` | 200, 304 |
| `GET /api/attempts/{id}/result` | — | 200 |
| `GET /api/attempts/{id}/report` | — | 200 |
| `GET /api/quizzes/{id}/statistics` | ? variant, runId, сторінка | 200 |
| `GET /api/quizzes/{id}/runs` | ? сторінка | 200 |
| `GET /api/runs/{id}/statistics` | — | 200 |
| `GET /api/quizzes/{id}/leaderboard` | ? сторінка | 200 |
| `GET /api/runs/{id}/leaderboard` | ? сторінка | 200 |
| `GET /api/attempts/mine` | ? сторінка | 200 |
| `GET /api/participants/{id}/attempts` | ? сторінка | 200 |

## [Гра наживо](LIVE.md)

| Метод і маршрут | Дані запиту | Успіх |
| --- | --- | --- |
| `POST /api/runs/{id}/live-token` | — | 200 |
| `GET /api/runs/{id}/live` | — | 200 |
| `GET /api/runs/{id}/players` | — | 200 |
| `GET /api/runs/{id}/live/media/{assetId}` | Необов’язковий заголовок `If-None-Match` | 200, 304 |
| `POST /api/runs/{id}/answers` | round, input | 200 |
| `POST /api/runs/{id}/{command}` | revision і поля команди | 200 |

## [Сумісність із попереднім API](EDITOR.md)

| Метод і маршрут | Дані запиту | Успіх |
| --- | --- | --- |
| `GET /api/categories` | — | 200 |
| `GET /categories` | — | 200 |
| `GET /categories/{id}` | — | 200 |
| `POST /categories` | name | 201 |
| `PUT /categories/{id}` | name | 200 |
| `DELETE /categories/{id}` | ? replacementId | 204 |
| `GET /quizzes/{quizId}/images` | — | 200 |
| `GET /quizzes/{quizId}/images/{imageId}` | — | 200 |
| `POST /quizzes/{quizId}/images` | multipart file | 201 |
| `PUT /quizzes/{quizId}/images/{imageId}` | multipart file | 200 |
| `DELETE /quizzes/{quizId}/images/{imageId}` | — | 204 |
| `GET /quizzes` | — | 200 |
| `GET /quizzes/{id}` | — | 200 |
| `PUT /quizzes` | id, title, description, categoryIds, settings | 200 |
| `POST /quizzes` | title, description, categoryIds, settings, questions | 201 |
| `DELETE /quizzes/{id}` | — | 204 |
