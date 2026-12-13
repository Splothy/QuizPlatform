# Quiz Platform

Quiz Platform — REST API для керування вікторинами, категоріями та зображеннями. Вікторина може належати до кількох категорій і мати власні налаштування. Після створення вікторини сервіс сповіщень записує подію в лог.

Проєкт використовує .NET 10, ASP.NET Core, MediatR, FluentValidation, LanguageExt, EF Core та PostgreSQL. Міграції застосовуються під час запуску API.

## Відповідність сутностей завданню

| Роль у завданні | Сутність | Призначення |
| --- | --- | --- |
| Main | `Quiz` | Вікторина з унікальною назвою, описом, датами створення й оновлення та налаштуваннями |
| Group | `Category` | Категорія вікторин з унікальною назвою |
| Link | `QuizCategory` | Зв’язок між вікториною та категорією зі складеним ключем `(QuizId, CategoryId)` |
| Attachment | `QuizImage` | Запис про зображення з оригінальним іменем файла та ID вікторини |
| Attributes | `QuizSettings` | Налаштування часу, перемішування запитань і показу правильних відповідей в одній колонці `jsonb` |

## Локальний запуск

Потрібні **.NET 10 SDK** і **Docker із Linux-контейнерами**. Виконуй команди PowerShell із кореня репозиторію.

1. Запусти PostgreSQL. У команді нижче використовуються прикладні облікові дані для локальної розробки.

   ```powershell
   docker run --detach --rm --name quizplatform-postgres --publish 127.0.0.1:55432:5432 --env POSTGRES_DB=quizplatform --env POSTGRES_USER=postgres --env POSTGRES_PASSWORD=quizplatform_dev postgres:18.3
   docker exec quizplatform-postgres pg_isready -h 127.0.0.1 -U postgres -d quizplatform
   ```

   Якщо PostgreSQL ще запускається, повтори другу команду, доки вона не покаже `accepting connections`.

2. Задай рядок підключення та запусти API.

   ```powershell
   $env:ConnectionStrings__DefaultConnection = "Host=127.0.0.1;Port=55432;Database=quizplatform;Username=postgres;Password=quizplatform_dev"
   dotnet run --project src/Api --launch-profile http
   ```

   Для наявного PostgreSQL підстав його параметри в той самий рядок підключення. Під час локального запуску файли зображень за замовчуванням зберігаються в `src/Api/images/{quizId}/{imageId}{extension}`. Каталог `images` визначається відносно кореня API (`ContentRootPath`). Інший каталог можна задати змінною `FileStorage__RootPath` з абсолютним шляхом або шляхом відносно кореня API. Завантажені файли ігноруються Git.

   Для розгортання задай через `FileStorage__RootPath` окремий каталог поза каталогом застосунку й надай процесу API доступ для читання та запису.

3. Відкрий [Swagger UI](http://localhost:5017/swagger/index.html) або [документ OpenAPI](http://localhost:5017/openapi/v1.json). Профіль `http` запускає API в середовищі Development, де доступна документація.

Щоб завершити роботу, зупини API через **Ctrl+C** і виконай `docker stop quizplatform-postgres`. Контейнер із цієї інструкції тимчасовий, тому після зупинки він видаляється разом зі своєю БД.

## Маршрути API

| Метод і маршрут | Дія |
| --- | --- |
| `GET /categories` | Отримати відсортований за назвою список категорій із прив’язаними вікторинами |
| `POST /categories` | Створити категорію |
| `GET /categories/{id}` | Отримати категорію за ID разом із прив’язаними вікторинами |
| `PUT /categories/{id}` | Перейменувати категорію |
| `DELETE /categories/{id}` | Видалити категорію, якщо вона не призначена жодній вікторині |
| `GET /quizzes` | Отримати вікторини з призначеними категоріями |
| `GET /quizzes/{id}` | Отримати вікторину з налаштуваннями та призначеними категоріями |
| `POST /quizzes` | Створити вікторину з категоріями й обов’язковим об’єктом `settings` та отримати її адресу в заголовку `Location` |
| `PUT /quizzes` | Оновити вікторину за ID у тілі запиту та синхронізувати її категорії |
| `DELETE /quizzes/{id}` | Видалити вікторину та пов’язані записи зображень і зв’язків із категоріями |
| `POST /quizzes/{quizId}/images` | Завантажити файл у полі `file` форми `multipart/form-data` |
| `GET /quizzes/{quizId}/images` | Отримати метадані всіх зображень вікторини |
| `GET /quizzes/{quizId}/images/{imageId}` | Отримати метадані одного зображення цієї вікторини |
| `PUT /quizzes/{quizId}/images/{imageId}` | Замінити файл через поле `file` форми `multipart/form-data` зі збереженням ID зображення |
| `DELETE /quizzes/{quizId}/images/{imageId}` | Видалити файл зі сховища та запис зображення з БД |

Щоб спробувати API у Swagger, створи категорію й використай її ID у масиві `categoryIds` під час створення вікторини. ID створеної вікторини знадобиться для завантаження зображення.

## Інтеграційні тести

Запусти Docker, а потім виконай із кореня репозиторію:

```powershell
dotnet test QuizPlatform.sln
```

Testcontainers запускає окремі екземпляри PostgreSQL для тестів. Контейнер із розділу локального запуску для цього не потрібен. Тести покривають маршрути API, валідацію, конфлікти, каскадне видалення та відкат транзакцій.
