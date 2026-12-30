# Quiboo

Платформа для створення квізів, самостійного проходження та ігор наживо. У цьому репозиторії є [фронтенд на React](frontend/) та [ASP.NET Core API](src/Api/API.md).

**[Відкрити Quiboo на Vercel](https://quiz-platform-lemon-kappa.vercel.app/)**

Після простою перший запит до API може тривати до хвилини, поки Render запускає сервер.

## Розгортання на Render Free

1. Зроби резервну копію PostgreSQL. Під час запуску API застосовує міграції. Квізи навчальної версії стануть приватними чернетками SuperAdmin.
2. Для Docker-сервісу задай `ASPNETCORE_ENVIRONMENT=Production`, `ConnectionStrings__DefaultConnection`, `DataProtection__Certificate`, `DataProtection__Password` та `Cors__AllowedOrigins__0` з точною адресою сайту на Vercel. Збережи сертифікат і пароль для наступних запусків. Для перевірки готовності використовуй `/health/ready`.
3. У Vercel задай корінь `frontend` і `API_ORIGIN` з адресою Render. Запити до `/api` проходять через Vercel. SignalR підключається напряму до `/hubs/live`.
4. Для активації власника, реєстрації поштою і входу через Google див. [налаштування акаунтів](src/Api/ACCOUNTS.md). Для постійного зберігання зображень налаштуй [R2](src/Api/EDITOR.md). Файлова система Render Free тимчасова.

## Локальний запуск фронтенду

Для тестування Quiboo запусти [API з профілем quiboo](src/Api/ACCOUNTS.md#локальний-запуск) на окремій локальній базі `quiboo_dev`. Сервер автоматично застосує міграції. Тестові листи для [реєстрації](https://localhost:5173/register) та відновлення пароля у Windows шукай в `%LOCALAPPDATA%\Quiboo\Mail`. Для Google потрібні окремі налаштування OAuth. У другому терміналі з кореня репозиторію виконай команди з Node.js 24 та SDK .NET 10.

```powershell
cd frontend
npm ci
npm run dev -- --strictPort
```

Відкрий [каталог](https://localhost:5173/). Запускай [Vite](https://vite.dev/config/server-options#server-https) та API під одним користувачем із довіреним [сертифікатом розробки ASP.NET Core](https://learn.microsoft.com/en-us/dotnet/core/tools/dotnet-dev-certs). Vite автоматично завантажує цей сертифікат, видаляє тимчасові файли після читання й перевіряє TLS при передачі `/api/*` на `https://localhost:7015`. Після заміни сертифіката перезапусти обидва сервери. Для іншої адреси API скопіюй [frontend/.env.example](frontend/.env.example) у `frontend/.env.local`, зміни `API_ORIGIN` і перезапусти Vite.

Публічний каталог показує опубліковані квізи. У новій базі він може бути порожнім. Створення квізів потребує входу.

Для [конфігурації Vercel](https://vercel.com/docs/project-configuration/vercel-ts) кореневою папкою є `frontend`. До розгортання задай `API_ORIGIN` як HTTPS-адресу сумісного бекенду без шляху й кінцевого слеша. [Правило для API](frontend/vercel.ts) стоїть перед маршрутом SPA. Якщо `API_ORIGIN` відсутня, збірка використовує наявну змінну `VITE_API_URL`. Налаштування проксі й cookie описані в [контрактах API](src/Api/API.md).

Для статистики відвідувань увімкни [Web Analytics](https://vercel.com/docs/analytics/quickstart) у проєкті Vercel до розгортання. Збірка перевіряє системну змінну `VERCEL_ENV=production`. У локальній розробці й попередньому перегляді відстеження вимкнено. Навіть у production скрипт завантажується лише після згоди на одній із чотирьох сторінок (`/`, `/privacy`, `/cookies`, `/terms`). Внутрішні графіки в `/admin/analytics` використовують агреговані дані ігор із власного API.

## Створення та проходження квізів · рівень A

Нижче описана попередня навчальна версія. Для поточного підключення користуйся розділом локального запуску фронтенду вище.

**Підсумок E.** React 19, Vite 8 та TypeScript у строгому режимі. Пошук за назвою можна поєднати з вибором категорії. Натисни `/`, щоб перейти до пошуку. Фільтри зберігаються через `useEffect` у localStorage. Результати обчислюються під час рендерингу. Компоненти отримують дані й обробники через props.

**Підсумок D.** [React Router](frontend/src/app/routes.ts) показує каталог на `/`, деталі на `/quizzes/:quizId` і сторінку 404 для невідомих адрес. Спільна шапка передає пошуковий запит у каталог через `Outlet`. [API-модуль](frontend/src/shared/api/quizzesApi.ts) паралельно запитує квізи й категорії. Вибір картки або пряме відкриття її URL завантажує деталі за ID. TanStack Query передає сигнал скасування у fetch і керує станами завантаження, помилки й повтору. Каталог розрізняє порожню БД і відсутність збігів.

**Підсумок C.** [Форма створення](http://127.0.0.1:5173/quizzes/new) використовує React Hook Form, `useFieldArray`, [схему Zod](frontend/src/routes/create-quiz/quizSchema.ts) та `useMutation`. Вибери принаймні одну категорію. Для кожного питання заповни чотири варіанти й познач одну правильну відповідь. Порожнє поле часу вимикає таймер. Під час POST форма заблокована. Після успіху натисни «Відкрити квіз», потім «Почати квіз». У разі помилки введені дані зберігаються.

На `/quizzes/:quizId/play` кожне питання приймає одну відповідь або пропуск після завершення часу. Якщо ввімкнено перемішування, порядок визначається один раз на спробу. Після останнього питання «Результат» відкриває `/quizzes/:quizId/result`. Спроба зберігається в пам’яті, тому оновлення сторінки гри починає її заново, а пряме посилання на результат без завершеної спроби веде до деталей. Повторне проходження скидає попередні відповіді.

**Підсумок B.** [QuizProvider](frontend/src/shared/features/quiz-session/QuizProvider.tsx) створює одне сховище Zustand на квіз, як `QueueProvider` із ЛР №12. Context передає стабільне посилання на сховище. [useQuizSession](frontend/src/shared/features/quiz-session/quizContext.ts) вибирає потрібні значення через `useStore` і `useShallow`. Наприклад, `QuizProgress` читає лише номер і кількість питань. Вибір відповіді їх не змінює. `useQuizDispatch` повертає стабільну функцію для надсилання дій. Текст питань і варіанти залишаються в даних API.

**Чому Container/Presentational.** За прикладом `BrewTimer` і `TimerView` із ЛР №7 [QuizGame](frontend/src/routes/play/components/QuizGame.tsx) запускає спробу, обробляє відповіді, тайм-аут і перехід до результату. [QuestionView](frontend/src/routes/play/components/QuestionView.tsx) отримує через props текст, варіанти, вибір, стан блокування й обробники. Це дозволяє перевірити вигляд питання без роутера, API та Zustand. Так окремо перевірено початковий стан, правильну й помилкову відповіді, приховану підказку та пропуск.

**Підсумок A.** [QueryClient](frontend/src/app/queryClient.ts) створюється один раз у застосунку. [Запити](frontend/src/shared/api/quizzesApi.ts) використовують `queryOptions`, `useQuery` і `fetch` із сигналом скасування. Дані вважаються свіжими 60 секунд. Кожен квіз має власний ключ, тому під час переходу між різними ID сторінка читає відповідні деталі. У разі помилки користувач може повторити запит. Сторінку створення завантажуємо окремо через `lazy` маршруту.

| Ключ кешу | Де використовуємо | Після успішного створення |
| --- | --- | --- |
| `['quizzes', 'list']` | Картки каталогу | Позначаємо список застарілим. При поверненні каталог запитує його ще раз |
| `['categories']` | Фільтр і форма | Оновлюємо категорії, бо вони містять пов’язані квізи |
| `['quizzes', 'detail', quizId]` | Деталі, гра, результат | Зберігаємо кеш інших квізів |

Форма надсилає `categoryIds` і питання через `useMutation`. Після успішного POST викликаємо `invalidateQueries` для списку та категорій. [Схеми Zod](frontend/src/shared/types/quiz.ts) перевіряють відповіді API перед записом у кеш. Для типів використовуємо `z.infer`. Налаштування часу, перемішування й показу правильних відповідей допускають `null`.

### React Profiler

Під час введення назви `QuizList` отримує новий відфільтрований масив. Картка «Основи React» залишається в результатах із тим самим об’єктом `quiz`, але раніше рендерилася після кожного символу. Застосовано [memo для QuizCard](frontend/src/routes/quizzes/components/QuizCard.tsx).

У Chrome із Vite dev і StrictMode тимчасово обгорнули вміст `QuizList` і `QuizCard` у React `<Profiler>`. React Compiler вимкнений. Для обох вимірювань використано той самий каталог із двох квізів «Основи React» та «Столиці Європи». Після завантаження без фільтрів вводили `React` по одній літері з інтервалом 35 мс. Повторили по п’ять разів до й після єдиної зміни з `memo`. Початкове монтування й очищення пошуку виключено.

| Показник за одне введення | До | Після |
| --- | ---: | ---: |
| Оновлення списку за викликами `onRender` | 5 | 5 |
| Оновлення картки «Основи React» | 5 | 0 |
| Медіана суми `actualDuration` для вмісту списку | 3,6 мс | 0,1 мс |

Час залежить від середовища. Кількість оновлень збігалася в усіх п’яти повторах кожної серії.

### Перевірки рівня A

У `frontend/` виконай `npm test`. [12 тестів](frontend/tests/) використовують Vitest, jsdom, React Testing Library, user-event, jest-dom і MSW. Кожен тест запускає окремий роутер у пам’яті, QueryClient та відповідний екран. MSW перехоплює HTTP-запити, тому сервер і БД для тестів не потрібні.

- [Каталог](frontend/tests/catalog.test.tsx) — асинхронне завантаження, фільтри, порожній список, помилка й повтор, некоректна відповідь, зміна ID.
- [Форма](frontend/tests/createQuiz.test.tsx) — валідація без POST, конфлікт назви, захист від подвійного надсилання й оновлення кешу.
- [Проходження](frontend/tests/play.test.tsx) — блокування відповіді, пропуск за таймером, результат, повтор і пряме відкриття результату без спроби.

### Дерево компонентів

```mermaid
flowchart TD
    App --> QueryClientProvider --> RouterProvider --> RootLayout
    RootLayout --> SearchBar
    RootLayout --> Outlet
    Outlet --> QuizzesPage
    Outlet --> CreateQuizPage
    CreateQuizPage --> RequestError
    CreateQuizPage --> QuizForm
    QuizForm --> FormProvider
    FormProvider --> QuestionFields["QuestionFields × N"]
    Outlet --> QuizLayout
    QuizLayout --> QuizProvider
    QuizProvider --> QuizOutlet["Outlet"]
    QuizOutlet --> QuizDetailsPage
    QuizOutlet --> PlayPage
    QuizOutlet --> ResultPage
    PlayPage --> QuizGame
    PlayPage --> QuizProgress
    QuizGame --> QuizTimer
    QuizGame --> QuestionView
    QuestionView --> Icon
    Outlet --> NotFoundPage
    QuizzesPage --> RequestError
    QuizLayout --> RequestError
    QuizLayout --> NotFoundPage
    QuizzesPage --> CategoryFilter
    QuizzesPage --> QuizList
    QuizList --> QuizCard["QuizCard × N"]
    SearchBar --> Icon
    CategoryFilter --> Icon
    QuizCard --> Icon
    QuizCard --> QuizMetadata
    QuizDetailsPage --> QuizMetadata
    QuizDetailsPage --> Icon
    QuizMetadata --> Icon
```

`PlayPage` створює `<QuizProgress />` і передає його в `QuizGame` через пропс `progress`.

### Потік даних на рівні A

```mermaid
flowchart TD
    Filters["useLocalStorage: пошук і категорія"] --> RootLayout
    Filters --> QuizzesPage
    RootLayout -->|Outlet: пошук| QuizzesPage
    API["ASP.NET Core API"] -->|GET, перевірка Zod| Cache["TanStack Query"]
    Cache -->|список і категорії| QuizzesPage
    QuizzesPage -->|props| QuizList
    Cache -->|категорії| CreateQuizPage
    CreateQuizPage -->|props| QuizForm
    QuizForm -->|FormProvider| QuestionFields
    QuizForm -->|useMutation| Mutation["Створення квізу"]
    Mutation -->|POST| API
    Mutation -->|інвалідація списку й категорій після успіху| Cache
    Cache -->|деталі за ID| QuizLayout
    QuizLayout -->|Outlet: квіз| QuizDetailsPage
    QuizLayout -->|Outlet: квіз| PlayPage
    QuizLayout -->|Outlet: квіз| ResultPage
    PlayPage -->|квіз| QuizGame
    QuizProvider -->|створює| Session["Zustand + quizReducer"]
    QuizDetailsPage -->|reset| Session
    QuizGame -->|started, answered, skipped, next| Session
    Session -->|поточне питання, вибір і час| QuizGame
    Session -->|номер і кількість питань| QuizProgress
    Session -->|відповіді завершеної спроби| ResultPage
    QuizGame -->|props| QuestionView
    QuestionView -->|onAnswer, onNext| QuizGame
    QuizGame -->|кінцевий час| Timer["QuizTimer + useCountdown"]
    Timer -->|onTimeout| QuizGame
    ResultPage --> Score["Кількість правильних відповідей і відсоток"]
```

Провайдер скидається при зміні ID квізу. [Редюсер](frontend/src/shared/features/quiz-session/quizReducer.ts) ігнорує повторні відповіді та події від попереднього питання. Значення `null` означає пропуск, а відсутність запису — очікування відповіді. Результат обчислюється з відповідей і даних квізу.

### Перевірка доступності

У локальному Chrome виконано автоматичну перевірку **axe-core 4.14.1**. Після виправлень у перевірених станах виявлено 0 порушень.

| Маршрут | Перевірені стани |
| --- | --- |
| `/` | Каталог |
| `/quizzes/new` | Форма, помилки валідації, успіх, відсутність категорій, помилки GET та POST |
| `/quizzes/:quizId` | Деталі й квіз без питань |
| `/quizzes/:quizId/play` | Питання, відповідь і завершення часу |
| `/quizzes/:quizId/result` | Підсумок спроби |
| `*` | Сторінка 404 |

Лише клавіатурою пройдено створення квізу, вибір відповіді, перегляд результату й повернення до каталогу. На екранах від 320 до 768 px перевірено відсутність горизонтального прокручування каталогу, форми, деталей і гри.

Перевірки у `frontend/` — `npm run lint`, `npm run format:check`, `npm test` і `npm run build`. Збірка запускає `tsc --noEmit` для застосунку та тестів у режимі `strict` перед Vite.

OpenAI Codex допомагав із плануванням та вирішенням проблем.

## ASP.NET Core API

Quiz Platform — REST API для керування вікторинами, запитаннями, відповідями, категоріями та зображеннями. Вікторина може належати до кількох категорій і мати власні налаштування. Після створення вікторини сервіс сповіщень записує подію в лог.

Проєкт використовує .NET 10, ASP.NET Core, MediatR, FluentValidation, LanguageExt, EF Core та PostgreSQL. Міграції застосовуються під час запуску API.

## Відповідність сутностей завданню

| Роль у завданні | Сутність | Призначення |
| --- | --- | --- |
| Main | `Quiz` | Вікторина з унікальною назвою, описом, датами створення й оновлення та налаштуваннями |
| Group | `Category` | Категорія вікторин з унікальною назвою |
| Link | `QuizCategory` | Зв’язок між вікториною та категорією зі складеним ключем `(QuizId, CategoryId)` |
| Attachment | `QuizImage` | Запис про зображення з оригінальним іменем файла та ID вікторини |
| Attributes | `QuizSettings` | Налаштування часу, перемішування запитань і показу правильних відповідей в одній колонці `jsonb` |
| Питання | `Question` | Текст і позиція у вікторині |
| Відповідь | `Answer` | Текст, позиція в питанні й ознака правильної відповіді |

## Локальний запуск

Потрібні **.NET 10 SDK** і **Docker із Linux-контейнерами**. Виконуй команди PowerShell із кореня репозиторію.

1. Запусти Docker Desktop. Якщо контейнер `quizplatform-postgres` уже створено й зупинено, виконай `docker start quizplatform-postgres`. Якщо він працює, переходь до пункту 2. Для першого запуску створи контейнер з локальними обліковими даними.

   ```powershell
   docker run --detach --name quizplatform-postgres --publish 127.0.0.1:55432:5432 --env POSTGRES_DB=quizplatform --env POSTGRES_USER=postgres --env POSTGRES_PASSWORD=quizplatform_dev postgres:18.3
   docker exec quizplatform-postgres pg_isready -h 127.0.0.1 -U postgres -d quizplatform
   ```

   Якщо PostgreSQL ще запускається, повтори другу команду, доки вона не покаже `accepting connections`.

2. Задай рядок підключення та запусти API.

   ```powershell
   $env:ConnectionStrings__DefaultConnection = "Host=127.0.0.1;Port=55432;Database=quizplatform;Username=postgres;Password=quizplatform_dev"
   dotnet run --project src/Api --launch-profile http
   ```

   Профіль `http` має власний рядок підключення в `launchSettings.json`. Для іншої БД задай її параметри через `ConnectionStrings__DefaultConnection`, встанови `$env:ASPNETCORE_ENVIRONMENT = "Development"` і запусти `dotnet run --project src/Api --no-launch-profile -- --urls http://localhost:5017`. Перед запуском перевір адресу БД, бо міграції застосовуються автоматично.

   Під час локального запуску файли зображень за замовчуванням зберігаються в `src/Api/images/{quizId}/{imageId}{extension}`. Каталог `images` визначається відносно кореня API (`ContentRootPath`). Інший каталог можна задати змінною `FileStorage__RootPath` з абсолютним шляхом або шляхом відносно кореня API. Завантажені файли ігноруються Git.

   Для розгортання задай через `FileStorage__RootPath` окремий каталог поза каталогом застосунку й надай процесу API доступ для читання та запису.

3. Відкрий [Swagger UI](http://localhost:5017/swagger/index.html) або [документ OpenAPI](http://localhost:5017/openapi/v1.json). Профіль `http` запускає API в середовищі Development, де доступна документація.

Щоб завершити роботу, зупини Vite та API через **Ctrl+C** і виконай `docker stop quizplatform-postgres`. Створений за цією інструкцією контейнер зберігає дані між зупинкою й повторним запуском.

## Маршрути API

| Метод і маршрут | Дія |
| --- | --- |
| `GET /categories` | Отримати відсортований за назвою список категорій із прив’язаними вікторинами |
| `POST /categories` | Створити категорію |
| `GET /categories/{id}` | Отримати категорію за ID разом із прив’язаними вікторинами |
| `PUT /categories/{id}` | Перейменувати категорію |
| `DELETE /categories/{id}` | Видалити категорію, якщо вона не призначена жодній вікторині |
| `GET /quizzes` | Каталог з категоріями й `questionCount` без масивів питань |
| `GET /quizzes/{id}` | Деталі з категоріями, налаштуваннями та впорядкованими `questions` і `answers` зі стабільними ID |
| `POST /quizzes` | Створити вікторину з питаннями одним запитом. У відповіді `201` є ID, заголовок `Location` веде на деталі |
| `PUT /quizzes` | Оновити метадані й категорії за ID у тілі запиту. Збережені питання не змінюються |
| `DELETE /quizzes/{id}` | Видалити вікторину, питання, відповіді, записи зображень і зв’язки з категоріями |
| `POST /quizzes/{quizId}/images` | Завантажити файл у полі `file` форми `multipart/form-data` |
| `GET /quizzes/{quizId}/images` | Отримати метадані всіх зображень вікторини |
| `GET /quizzes/{quizId}/images/{imageId}` | Отримати метадані одного зображення цієї вікторини |
| `PUT /quizzes/{quizId}/images/{imageId}` | Замінити файл через поле `file` форми `multipart/form-data` зі збереженням ID зображення |
| `DELETE /quizzes/{quizId}/images/{imageId}` | Видалити файл зі сховища та запис зображення з БД |

## Приклади для локальної перевірки

У Rider відкрий [src/Api/Api.http](src/Api/Api.http) і виконай запити послідовно на порожній БД. Вони створюють дві категорії, отримують їхні ID, додають квізи з таймером і без нього та читають каталог і деталі. Дані не додаються під час запуску сервера. На заповненій БД пропусти створення наявних категорій і квізів. Для Swagger підстав справжні ID замість змінних Rider.

- Для створення потрібні назва (3–255 символів), опис (3–500), непорожній `categoryIds` і об'єкт `settings`. Час у секундах додатний або `null`.
- Новий клієнт передає `questions` з одним або кількома питаннями. Для кожного потрібні `text` і чотири `answers` з полями `text` та `isCorrect`. Правильна лише одна відповідь. Порядок задають масиви. Для сумісності старий запит без `questions` або з `null` створює квіз без питань, а `[]` дає 400.
- Помилки полів повертаються в `errors`, наприклад `Questions[0].Answers[2].Text`. Невідома категорія дає 404, повторна назва — 409. Невалідний квіз не записується частково.
- Деталі містять `isCorrect` для самоперевірки. Спроби й результати не записуються на сервері. `showCorrectAnswers` визначає поведінку інтерфейсу й не приховує дані від клієнта.

## Docker та режим демонстрації

Із кореня виконай `docker build -t quizplatform-api .`. Контейнер слухає порт `PORT` (типово 8080). Задай `ConnectionStrings__DefaultConnection` для доступного з контейнера PostgreSQL через змінні середовища. Не додавай секрети до Git. Для локальних файлів у контейнері налаштуй окремий доступний для запису том через `FileStorage__RootPath`.

У Development дозволено CORS з `http://localhost:5173` і `http://127.0.0.1:5173`. Для публічного API задай `Cors__AllowedOrigins__0` рівним точному HTTPS origin сайту без завершального слеша.

Режим `PublicDemo` вимкнений. Поза Development обов'язково налаштуй [захист ключів Data Protection](src/Api/ACCOUNTS.md) до старту API.

## Інтеграційні тести

Запусти Docker, а потім виконай із кореня репозиторію:

```powershell
dotnet test QuizPlatform.sln
```

Testcontainers запускає окремі екземпляри PostgreSQL для тестів. Контейнер із розділу локального запуску для цього не потрібен. Тести покривають маршрути API, валідацію, конфлікти, каскадне видалення та відкат транзакцій.
