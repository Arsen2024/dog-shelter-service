# Dog Shelter Management System

## Лаб. 08 — події каталогу через RabbitMQ

Запустіть Docker Desktop. З кореня репозиторію виконайте `dotnet run --project Platform.AppHost`. Для AppHost потрібен .NET 10 SDK, для сервісів — ASP.NET Core Runtime 8.0. AppHost піднімає RabbitMQ з постійним томом і MongoDB як одновузловий replica set. Міграція EF Core створює `DogsDb.dbo.CatalogOutbox`, а старт AdoptionsService застосовує SQL-міграцію для `Dogs.WeightKg`, `Dogs.CatalogVersion` і `ProcessedEvents`.

### Події й копії даних

| Подія DogsService | Routing key | AdoptionsService | HealthService |
|---|---|---|---|
| `DogRegistered` | `dog.registered` | Створює локальний рядок собаки | |
| `DogWeightChanged` | `dog.weight_changed` | Оновлює поточну вагу | |
| `DogStatusChanged` | `dog.status_changed` | Оновлює поточний статус | |
| `DogRenamed` | `dog.renamed` | Оновлює поточне ім'я | Оновлює `dogName` у медичних картках, щепленнях і візитах |

Кожна версія події містить повний стан довідника для Adoptions. `ApplicationDogs.DogName` і `veterinaryVisits.dogSnapshot` зберігають історичні значення. Вага в Adoptions для наявних собак заповнюється після першої події для відповідної собаки.

DogsService записує подію в outbox разом зі зміною собаки в одній транзакції EF Core. Фоновий відправник публікує в `catalog-events` і видаляє рядок після підтвердження RabbitMQ. Коли брокер недоступний, подія чекає в SQL Server. Якщо процес перервався після підтвердження, можливе повторне надсилання з тим самим EventId.

Кожен споживач має durable-чергу з підпискою `dog.*`. Adoptions зберігає EventId і оновлює довідник в одній транзакції Unit of Work. Health застосовує перейменування і записує EventId в одній транзакції MongoDB. `catalogVersion` у копіях захищає від запізнілих подій. Тимчасовий збій допускає до трьох повторів у черзі відповідного сервісу. Некоректні повідомлення та вичерпані повтори потрапляють через `catalog-events.dlx` у `adoptions.catalog-sync.dlq` або `health.catalog-sync.dlq`.

### Демонстрація

1. Відкрийте [RabbitMQ Management](http://localhost:15672) під користувачем `guest`. Локальний пароль згенеровано в **Aspire Dashboard → Resources → Parameters → messaging-password**. У **Exchanges** видно `catalog-events` і `catalog-events.dlx`. У **Queues and Streams** видно дві черги споживання та дві DLQ.
2. Зупиніть `adoptions-api` у **Resources**. Виконайте зміни ваги й назви через Gateway. Приклад використовує собаку з початкових даних.

   ```powershell
   $gateway = 'http://localhost:5000'
   $dogId = 'd0000000-0000-0000-0000-000000000001'
   $url = "$gateway/api/dogs/$dogId"
   $before = Invoke-RestMethod $url
   $newWeight = [decimal]$before.weight + 0.25
   $newName = 'Rex Lab 08 ' + (Get-Date -Format 'HHmmss')
   $correlation = 'lab08-rename-' + (Get-Date -Format 'HHmmss')
   Invoke-RestMethod "$url/weight" -Method Put -ContentType 'application/json' -Body (@{weight=$newWeight} | ConvertTo-Json)
   Invoke-RestMethod "$url/name" -Method Put -ContentType 'application/json' -Headers @{'X-Correlation-Id'=$correlation} -Body (@{name=$newName} | ConvertTo-Json)
   ```

3. У `adoptions.catalog-sync` натисніть **Get messages** із поверненням у чергу. Звірте `message_id` з `eventId` у JSON, заголовки `x-correlation-id` та `traceparent`. Скопіюйте тіло і властивості `DogRenamed` та опублікуйте його повторно в `catalog-events` з ключем `dog.renamed`. Збережіть той самий `message_id`, тип, `content_type=application/json` і заголовки.
4. Запустіть `adoptions-api`. На його REST endpoint `http` у **Actions → View details** виконайте `GET /api/dogs`. Перевірте нові ім’я та вагу, а в SQL — один рядок у `dbo.ProcessedEvents` для EventId дубліката. У Gateway запити `GET /api/medical-records/by-dog/{id}`, `GET /api/vaccinations/by-dog/{id}` і `GET /api/visits/by-dog/{id}` покажуть нове ім’я. Запис у `ApplicationDogs` збереже ім’я на момент подання.
5. У **Structured logs** Aspire знайдіть перейменування за значенням `$correlation` і відкрийте trace. У ньому видно HTTP PUT, `Publish DogRenamed`, `Consume DogRenamed` в обох сервісах та SQL і MongoDB spans.
6. Для перевірки DLQ опублікуйте в `catalog-events` повідомлення з ключем `dog.renamed`, типом `DogRenamed`, `content_type=application/json` і тілом `{not-json`. У кожній DLQ отримайте повідомлення з поверненням у чергу. Заголовок `x-death` покаже `reason=rejected`.
7. Після демонстрації поверніть ім’я і вагу з `$before` через ті самі PUT-запити.

## Лаб. 07 — стійкість, метрики та health checks

Запустіть Docker Desktop у режимі Linux-контейнерів. З кореня репозиторію виконайте `dotnet run --project Platform.AppHost`. Стек використовує .NET 10 SDK для AppHost і ASP.NET Core Runtime 8.0 для сервісів. У терміналі з'явиться посилання на Aspire Dashboard. Gateway доступний на [localhost:5000](http://localhost:5000).

### Політики клієнтів агрегатора

| Клієнт | gRPC-повтори | Початковий backoff | Таймаут HTTP-спроби / пайплайна / дедлайн RPC | Поріг відмов / мінімум викликів / вікно / пауза | Обґрунтування |
|---|---:|---:|---|---|---|
| `dogs-api` | 3 | 120 мс | 2 с / 10 с / 9 с | 25% / 3 / 10 с / 8 с | Каталог дає актуальний статус собаки. Більше спроб покривають короткі збої. Нижчий поріг раніше відкриває circuit при систематичних відмовах. |
| `adoptions-api` | 2 | 150 мс | 1,5 с / 7 с / 6 с | 40% / 4 / 10 с / 7 с | Заявка потрібна для побудови картки. Дві повторні спроби допомагають пережити короткий збій у межах дедлайну. |
| `health-api` | 1 | 100 мс | 0,75 с / 3 с / 2 с | 60% / 4 / 8 с / 6 с | Медичні дані доповнюють картку. Короткий дедлайн дозволяє швидко повернути доступні дані з `warnings`. |

Кожен клієнт фабрики отримує один HTTP-пайплайн. Повтори HTTP використовують експоненційний backoff із jitter і вимкнені для небезпечних методів. gRPC-канал повторює лише перелічені RPC читання зі статусом `Unavailable`. Лічильник викликів для gRPC circuit breaker враховує фінальні результати RPC після повторів. Після паузи перший виклик перевіряє відновлення залежності.

### Probes і кеш

| Endpoint | Що перевіряє | HTTP-код |
|---|---|---|
| `/health/live` | Процес, тег `live` | 200 |
| `/health/ready` | Залежності з тегом `ready`, JSON з деталями | 200 для `Healthy` та `Degraded`, 503 для `Unhealthy` |
| `/health` | Псевдонім readiness для AppHost у Development | 200 або 503 |

SQL Server виконує `SELECT 1`, MongoDB виконує `ping` чинним клієнтом HealthService. В Aggregator кожен gRPC health check має дедлайн 2 с. Redis має статус `Degraded` при відмові. На промаху L1 DogsService читає SQL Server, а агрегатор збирає картку через gRPC. Попередження про збій кешу містять `CorrelationId`.

### Перевірка через Aspire Dashboard

1. У **Resources** дочекайтеся статусу **Running**. Для сервісних probes відкрийте **Actions → View details** і скопіюйте адресу з рядка endpoint `http`. Для Gateway скористайтеся портом 5000.
2. Створіть тестову заявку через Gateway. У **Metrics** виберіть `adoptions-api`, `AdoptionsService.Api` і `adoptions.created`. Тег `application.status=Submitted` відображає створення. Метрики `*.operation.duration` фіксують успіх, помилку й скасування. `*.operations.inflight` показує поточну кількість бізнес-операцій у роботі.

   ```powershell
   $gateway = 'http://localhost:5000'
   $dogId = 'd0000000-0000-0000-0000-000000000001'
   $body = @{
       adopterId = 'b0000000-0000-0000-0000-000000000002'
       dogId = $dogId
   } | ConvertTo-Json
   $application = Invoke-RestMethod "$gateway/api/applications" -Method Post -ContentType 'application/json' -Body $body
   $cardUrl = "$gateway/api/aggregator/applications/$($application.id)/full"
   ```

3. Зупиніть `health-api` у **Resources**. Виконайте серію запитів до нової заявки. Якщо картку вже прогріто, дочекайтеся її TTL 45 с. Кожна часткова відповідь містить доступні дані та `warnings` від HealthService.

   ```powershell
   1..7 | ForEach-Object {
       $watch = [Diagnostics.Stopwatch]::StartNew()
       $card = Invoke-RestMethod $cardUrl -Headers @{ 'X-Correlation-Id' = "lab07-health-$_" }
       [pscustomobject]@{ Attempt = $_; ElapsedMs = $watch.ElapsedMilliseconds; Warnings = $card.warnings }
   }
   curl.exe -i -H 'X-Correlation-Id: lab07-http-ready' "$gateway/health/ready"
   ```

   У **Structured logs** знайдіть `OnRetry` і `OnCircuitOpened`, а в **Traces** відкрийте пов'язаний trace за `CorrelationId`. У **Metrics** виберіть метр `Polly`, метрику `resilience.polly.strategy.events` і фільтри `event.name` та `pipeline.name`. Для Gateway `OnRetry` виникає під час HTTP-перевірки агрегатора. Порівняйте `resilience.polly.pipeline.duration` і `resilience.polly.strategy.attempt.duration`. Перша охоплює весь пайплайн, друга показує тривалість окремих спроб. Після запуску HealthService дочекайтеся наступного виклику й перевірте `OnCircuitClosed`.
4. Зупиніть `redis`. Відкрийте `/health/ready` на REST-порті `dogs-api`. Очікуйте 200 і `Degraded` для Redis. Виконайте GET до картки, якої немає в L1, або зачекайте щонайменше 20 с після останнього читання картки. Перевірте 200, попередження Redis і SQL-span у трасі. Запустіть `redis`.
5. Зупиніть `sql-server`. Перевірте на REST-порті `dogs-api`, що `/health/live` повертає 200, а `/health/ready` повертає 503 з `dogs-sql: Unhealthy`. Запустіть `sql-server` і дочекайтеся відновлення readiness.

[Результати перевірки та скріни Aspire Dashboard](docs/lab-07/verification.md)

## Лаб. 06 — gRPC і дворівневе кешування

Для платформи потрібні .NET 10 SDK, ASP.NET Core Runtime 8.0 та Docker Desktop у режимі Linux-контейнерів. Після запуску Docker Desktop виконайте цю команду з кореня репозиторію.

```powershell
dotnet run --project Platform.AppHost
```

AppHost запускає Redis із постійним Docker-томом і передає `ConnectionStrings:redis` каталогу та агрегатору. Зовнішні REST-запити йдуть через Gateway на `http://localhost:5000`. Усередині платформи агрегатор викликає три API через логічні адреси `http://_grpc.<ім'я-ресурсу>`. Кожне API має окремий HTTP/2-порт для gRPC і HTTP/1.1-порт для REST. Сервери та клієнти компілюють ті самі контракти з папок `Protos`.

Для Swagger у **Resources** використовуйте endpoint `http` потрібного API. Endpoint `grpc` приймає HTTP/2-виклики.

### Кеш і перевірка інвалідації

| Дані | Ключ | L1, пам'ять | L2, Redis |
|---|---|---|---|
| Картка собаки | `dogs:dog:{id:N}` | 20 с без доступу, максимум 1 хв | 5 хв |
| Перша сторінка каталогу без фільтрів | `dogs:list:default` | 1 хв | 3 хв |
| Довідник порід | `dogs:reference:breeds` | 2 хв | 10 хв |
| Повна картка заявки | `aggregator:application-card:{id:N}` | | 45 с |

Після промахів L1 і L2 каталог читає SQL Server і заповнює обидва рівні. Після успішного запису DogsService видаляє картку собаки та стандартний список на обох рівнях перед поверненням відповіді. Фільтровані й нестандартні сторінки обслуговує SQL Server. При недоступності Redis каталог читає з пам'яті або SQL Server. Кеш агрегатора містить повні картки й має власний TTL, тому зміни в каталозі можуть бути відображені в картці заявки із затримкою до 45 с.

```powershell
$gateway = 'http://localhost:5000'
$dogId = 'd0000000-0000-0000-0000-000000000001'
$dogUrl = "$gateway/api/dogs/$dogId"

$before = Invoke-RestMethod $dogUrl
Invoke-WebRequest $dogUrl -Headers @{ 'X-Correlation-Id' = 'lab06-catalog-warm' }
Invoke-RestMethod "$dogUrl/weight" -Method Put -ContentType 'application/json' -Body '{"weight":30.25}'
Invoke-RestMethod $dogUrl
Invoke-RestMethod "$dogUrl/weight" -Method Put -ContentType 'application/json' -Body (@{ weight = $before.weight } | ConvertTo-Json)
```

У **Structured logs** знайдіть записи за `CorrelationId=lab06-catalog-warm` і відкрийте пов'язану трасу. Вона містить `Read catalog cache` із тегами `cache.level=L1` і `cache.result=hit`. SQL-span відсутній. Для перевірки L2 дочекайтеся завершення TTL картки в пам'яті та повторіть GET до закінчення TTL Redis. У **Metrics** виберіть `dogs-api`, метр `DogShelter.Cache` і лічильники `cache.hits` та `cache.misses`. Рівень кешу відображає тег `cache.level`.

### Агрегатор і відмови

```powershell
$adopterId = 'b0000000-0000-0000-0000-000000000001'
$applicationId = @(Invoke-RestMethod "$gateway/api/applications?adopterId=$adopterId")[0].id
$cardUrl = "$gateway/api/aggregator/applications/$applicationId/full"
Invoke-WebRequest $cardUrl -Headers @{ 'X-Correlation-Id' = 'lab06-aggregate' }
```

На промаху кешу агрегатор отримує заявку, потім паралельно запитує каталог і HealthService. У трасі видно клієнтські й серверні gRPC-spans, а в **Structured logs** можна відфільтрувати логи за `CorrelationId` та переглянути `RpcMethod`, `Peer`, `GrpcStatus` і `ElapsedMs`.

- Щоб перевірити відмову DogsService, зупиніть `dogs-api` у **Resources** і виконайте запит до картки, якої немає в агрегованому кеші. Можна також зачекати 45 с. Відповідь містить `200 OK`, доступні дані й `warnings`. Часткові відповіді агрегатор пропускає під час запису в кеш.
- Щоб перевірити відмову Redis, зупиніть `redis` і прочитайте собаку, якої немає в L1. GET повертає дані з SQL Server. Після перевірки відновіть `redis`.

### Результати перевірки

- [Повторний запит до DogsService з попаданням у L1 і без SQL-span](docs/lab-06/catalog-cache-hit.jpg)
- [Траса агрегатора з клієнтськими й серверними gRPC-spans](docs/lab-06/aggregator-grpc.jpg)
- [Метрика `cache.hits` в Aspire Dashboard](docs/lab-06/cache-hits-metric.jpg)
- [Методика та виміри HTTP REST і gRPC](docs/lab-06/verification.md)

## Лаб. 05 — платформа .NET Aspire

`Platform.slnx` об'єднує три сервіси притулку, AppHost, ServiceDefaults, шлюз YARP і агрегатор. Папки попередніх лабораторних описано в розділі 2. У рішенні вони згруповані під `Services`.

| Ресурс Aspire | Сервіс | Сховище | Рядок підключення |
|---|---|---|---|
| `dogs-api` | DogsService, каталог собак | SQL Server, `DogsDb`, EF Core | `ConnectionStrings:DogsDatabase` |
| `adoptions-api` | AdoptionsService, заявки | SQL Server, `AdoptionsDb`, ADO.NET/Dapper | `ConnectionStrings:AdoptionsDb` |
| `health-api` | HealthService, медичні картки | MongoDB 7, `HealthDb` | `ConnectionStrings:HealthDb` |
| `aggregator` | Картка заявки на прилаштування | | |
| `api-gateway` | Зовнішня точка входу YARP | | |

### Запуск

Потрібні .NET 10 SDK для Aspire 13.6.5 AppHost, ASP.NET Core Runtime 8.0 для API та запущений Docker Desktop у режимі Linux-контейнерів. Команда запускає платформу з кореня репозиторію.

```powershell
dotnet run --project Platform.AppHost
```

AppHost створює SQL Server і MongoDB із постійними Docker-томами. Пароль SQL Server генерується автоматично й зберігається в User Secrets AppHost. DogsService виконує EF-міграції та наповнює каталог. Для AdoptionsDb AppHost виконує наявні `schema.sql`, `procedures.sql` і `seed.sql` у цьому порядку. HealthService створює індекси й наповнює MongoDB вбудованими тестовими даними. Послідовність запуску — бази -> сервіси -> агрегатор -> шлюз.

Gateway доступний за адресою `http://localhost:5000`. Відкрийте Aspire Dashboard за посиланням із консолі AppHost. Для локальної демонстрації Gateway працює без токена. JWT вмикається налаштуваннями `Jwt__Enabled=true`, `Jwt__Authority` та `Jwt__Audience`.

### Запити через Gateway

```powershell
$gateway = 'http://localhost:5000'
$dogId = 'd0000000-0000-0000-0000-000000000001'
$adopterId = 'b0000000-0000-0000-0000-000000000001'

Invoke-RestMethod "$gateway/api/dogs/$dogId"
Invoke-RestMethod "$gateway/api/medical-records/by-dog/$dogId"
$applications = @(Invoke-RestMethod "$gateway/api/applications?adopterId=$adopterId")
$applicationId = $applications[0].id
Invoke-RestMethod "$gateway/api/applications/$applicationId"

$cardUrl = "$gateway/api/aggregator/applications/$applicationId/full"
curl.exe -i $cardUrl
```

Агрегатор отримує заявку й паралельно завантажує актуальні дані каталогу та короткі медичні відомості для собак у ній. При відмові DogsService або HealthService відповідь має статус `200 OK`, містить доступні дані й список `warnings` із назвою сервісу та ідентифікатором собаки. Якщо базову заявку не знайдено, відповідь має статус `404`. Якщо AdoptionsService недоступний, Gateway повертає відповідь агрегатора зі статусом `503` і ProblemDetails.

### Перевірка в Dashboard

1. У **Resources** дочекайтеся стану `Running` і перевірок `Healthy` для ресурсів, які мають health checks. Зробіть знімок списку.
2. Виконайте `curl.exe -i $cardUrl` і скопіюйте `X-Correlation-Id` із заголовків. У **Traces** відкрийте запит до `/api/aggregator/applications/{id}/full`. Розгорніть гілки Gateway → Aggregator → AdoptionsService / DogsService / HealthService. На шкалі часу видно паралельні запити до DogsService і HealthService. Для каталогів і заявок перевірте SQL spans, для медичної картки — MongoDB span. Зробіть знімок trace.
3. У **Structured logs** додайте фільтр за властивістю `CorrelationId` зі скопійованим значенням. Список містить записи шлюзу, агрегатора й трьох API. Зробіть знімок цього списку.
4. У **Resources** зупиніть `health-api` і повторіть `curl.exe -i $cardUrl`. Збережіть відповідь зі статусом `200 OK`, даними заявки й каталогу та `warnings` для `health-api`. Знову запустіть `health-api` і повторіть запит для повної картки.

Докази перевірки з одного запуску AppHost

- [Десять ресурсів у стані Running](docs/lab-05/resources.jpg)
- [Траса агрегувального запиту з паралельними викликами, SQL і MongoDB spans](docs/lab-05/trace.jpg)
- [Структуровані логи п'яти компонентів за одним CorrelationId](docs/lab-05/correlation-logs.jpg)
- [HTTP 200 із карткою та попередженням після зупинки health-api](docs/lab-05/partial-response.json)

## Попередні лабораторні

## 1. Предметна область

Система керування притулком. Співробітники ведуть облік собак, порід і вольєрів; люди подають заявки на прилаштування, які проходять перевірку й завершуються договором; ветеринари ведуть медичні картки, вакцинації та візити.

## 2. Структура репозиторію

```
DogsService.sln                      Каталог собак (Проєкт №2, EF Core)
DogsService.API / .Application / .Domain / .Infrastructure
database/catalog_schema.sql          SQL-схема Каталогу (генерується з міграцій, див. п. 7.1)
AdoptionService/                     Заявки на прилаштування (Проєкт №1, ADO.NET + Dapper)
  AdoptionsService.sln
  AdoptionsService.API / .Application / .Domain / .Infrastructure / .Tests
  database/                          schema.sql, procedures.sql, seed.sql, queries.sql, security.sql
HealthService/                       Медичні картки (Проєкт №3, MongoDB)
  HealthService.sln
  HealthService.API / .Application / .Domain / .Infrastructure / .Tests
  database/                          init.js, seed.js, queries.js, samples.json
docs/erd/                            ERD: catalog.dbml, adoptions.dbml (+ зображення)
docker-compose.yml                   MongoDB у Docker для окремого запуску HealthService
```

## 3. Bounded Contexts

| # | Сервіс | Проєкт | Технологія | Сутності / колекції (кожна належить рівно одному контексту) |
|---|---|---|---|---|
| 1 | **DogsService** (Каталог) | №2 | SQL Server + EF Core Code First | Dog, Breed, Kennel, DogProfile, Feature, DogFeature |
| 2 | **AdoptionsService** | №1 | SQL Server + ADO.NET/Dapper + збережувані процедури | Adopter, AdoptionApplication, ApplicationDog, ApplicationStatusHistory, AdoptionAgreement, Requirement, ApplicationRequirement (+ локальна копія Dogs) |
| 3 | **HealthService** | №3 | MongoDB | medicalRecords, vaccinations, veterinaryVisits |

Кожен сервіс має власну БД і автономну модель. Між базами **немає жодного FOREIGN KEY**: сервіси знають про собаку лише її ідентифікатор (`dogId`).

### Агрегати
- **Каталог:** Dog = Dog + DogProfile (1:1) + DogFeature[] (M:N). Breed, Kennel, Feature — довідники.
- **Adoptions:** AdoptionApplication = Application + ApplicationDog[] + StatusHistory[] + ApplicationRequirement[] + Agreement (1:1). Adopter — окремий агрегат.
- **Health:** MedicalRecord (вбудовані allergies / chronicConditions / notes), Vaccination (вбудований vaccines[]), VeterinaryVisit (reference на картку).

## 4. Політика дублювання даних і узгодженості

| Поле | Де зберігається | Джерело (власник) | Політика узгодженості |
|---|---|---|---|
| `ApplicationDogs.DogName` | AdoptionsDb | `DogsDb.Dogs.Name` | **знімок** на момент подання заявки, не оновлюється |
| `Dogs.Name`, `Dogs.Status`, `Dogs.WeightKg` (локальна копія) | AdoptionsDb | `DogsDb.Dogs` | **копія для читання**, оновлюється подіями каталогу від DogsService (eventual consistency, Лаб. 08) |
| `Dogs.Id` (локальна копія) | AdoptionsDb | `DogsDb.Dogs.Id` | той самий Id, без FK на DogsDb |
| `medicalRecords.dogName`, `vaccinations.dogName`, `veterinaryVisits.dogName` | HealthDb | `DogsDb.Dogs.Name` | **копія для читання**, оновлюється подіями `DogRenamed` |
| `veterinaryVisits.dogSnapshot.{name, breed, weightKg}` | HealthDb | `DogsDb.Dogs` / `Breeds` | **знімок** на момент візиту, не оновлюється |
| `medicalRecordId` у vaccinations / visits | HealthDb | `HealthDb.medicalRecords` | внутрішнє reference в межах БД, цілісність перевіряє застосунок |
| `DogsDb.Dogs.Status` (`Reserved`, `Adopted`) | DogsDb | **DogsDb** (власник) | змінюється DogsService за подіями `ApplicationApproved` / `AgreementSigned` від Adoptions; Adoptions у цю БД не пише (немає dual write) |
| `DogsDb.Dogs.Status` (`UnderTreatment`) | DogsDb | **DogsDb** (власник) | змінюється DogsService за подією від HealthService |

У локальному запуску без брокера попередні демонстрації використовують внутрішні endpoint-и
`PUT /api/internal/dogs/{id}` (Adoptions) і `PUT /api/internal/dogs/{dogId}/name` (Health). У платформі з RabbitMQ оновлення надходять через черги.

## 5. Вибір ключів

- **DogsDb, AdoptionsDb — `UNIQUEIDENTIFIER`.** Id собаки створюється в одному сервісі, а використовується в інших; GUID не потребує центральної послідовності. В Adoptions за замовчуванням `NEWSEQUENTIALID()` (менша фрагментація індексу).
- `ApplicationStatusHistory.Id` — `BIGINT IDENTITY`: один писач, послідовна вставка, це лише журнал.
- **HealthDb — `ObjectId`**, а `dogId` — рядок-UUID із Каталогу.

## 6. Зв'язки

### DogsDb
| Зв'язок | Тип | Де FK | При видаленні |
|---|---|---|---|
| Breeds → Dogs | 1:N | `Dogs.BreedId` | `Restrict` |
| Kennels → Dogs | 1:N | `Dogs.KennelId` (nullable) | `SetNull` |
| Dogs ↔ DogProfiles | 1:1 | `DogProfiles.DogId` (= PK) | `Cascade` |
| Dogs ↔ Features | M:N | `DogFeatures (DogId, FeatureId)`, поля `AssignedAt`, `Notes` | `Cascade` / `Restrict` |

### AdoptionsDb
| Зв'язок | Тип | Де FK | При видаленні |
|---|---|---|---|
| Adopters → AdoptionApplications | 1:N | `AdoptionApplications.AdopterId` | без каскаду |
| AdoptionApplications → ApplicationDogs | 1:N | `ApplicationDogs.ApplicationId` | `Cascade` |
| AdoptionApplications → ApplicationStatusHistory | 1:N | `ApplicationStatusHistory.ApplicationId` | `Cascade` |
| AdoptionApplications ↔ AdoptionAgreements | 1:1 | `AdoptionAgreements.ApplicationId` (= PK) | `Cascade` |
| AdoptionApplications ↔ Requirements | M:N | `ApplicationRequirements (ApplicationId, RequirementId)`, поля `IsFulfilled`, `CheckedAt`, `CheckedBy`, `Notes` | `Cascade` / без каскаду |
| AdoptionApplications ↔ Dogs (локальна копія) | M:N | `ApplicationDogs (ApplicationId, DogId)`, поля `DogName`, `Priority` | `Cascade` / без каскаду |

### ERD
Діаграми побудовано на https://dbdiagram.io із файлів `docs/erd/*.dbml`:

![Каталог](docs/erd/catalog.png)
![Adoptions](docs/erd/adoptions.png)

## 7. Розгортання з нуля

Вимоги: SQL Server (наприклад, `localhost\SQLEXPRESS`), `sqlcmd`, MongoDB 7 (локально або Docker), `mongosh`, .NET SDK.

> **Кодування.** `.sql`-файли збережено в UTF-8 (без BOM). Завжди запускайте `sqlcmd` з прапором `-f 65001`, інакше українські дані в `seed.sql` потраплять у БД перекрученими. Прапор `-I` обов'язковий (QUOTED_IDENTIFIER для фільтрованих індексів).

### 7.0 (Опційно) СУБД у Docker
```powershell
docker compose up -d mongo
```

### 7.1 DogsService — Проєкт №2 (EF Core)
Рядок підключення: `DogsService.API/appsettings.json` → `ConnectionStrings:DogsDatabase`.

Package Manager Console (Default project: `DogsService.Infrastructure`, Startup: `DogsService.API`):
```powershell
Drop-Database -Project DogsService.Infrastructure -StartupProject DogsService.API      # лише для чистого розгортання
Update-Database -Project DogsService.Infrastructure -StartupProject DogsService.API
Script-Migration -Idempotent -Output database\catalog_schema.sql -Project DogsService.Infrastructure -StartupProject DogsService.API
```
Те саме через CLI: `dotnet ef database update -p DogsService.Infrastructure -s DogsService.API`.
Довідники (породи, вольєри, характеристики) та 5 собак із профілями застосовуються міграціями (`HasData`).

### 7.2 AdoptionsService — Проєкт №1 (SQL Server)
```powershell
cd AdoptionService\database
sqlcmd -S localhost\SQLEXPRESS -E -C -I -f 65001 -i schema.sql
sqlcmd -S localhost\SQLEXPRESS -E -C -I -f 65001 -i procedures.sql
sqlcmd -S localhost\SQLEXPRESS -E -C -I -f 65001 -i seed.sql
sqlcmd -S localhost\SQLEXPRESS -E -C -I -f 65001 -i queries.sql      # перевірка
# опційно — окремий логін із мінімальними правами (пароль передається змінною)
sqlcmd -S localhost\SQLEXPRESS -E -C -I -f 65001 -v AppPassword="<ваш_пароль>" -i security.sql
```
Для SQL-автентифікації замініть `-E` на `-U sa -P <пароль>`. Усі скрипти ідемпотентні: повторний запуск не створює дублікатів.

### 7.3 HealthService — Проєкт №3 (MongoDB)
```powershell
cd HealthService\database
mongosh "mongodb://localhost:27017" --file init.js
mongosh "mongodb://localhost:27017" --file seed.js
mongosh "mongodb://localhost:27017" --file queries.js
```
`seed.js` використовує `replaceOne(..., {upsert: true})` за фіксованими `_id` — повторний запуск дублікатів не створює.

## 8. Запуск API

| Сервіс | Команда | Swagger |
|---|---|---|
| DogsService | `dotnet run --project DogsService.API --urls http://localhost:5001` | `http://localhost:5001/swagger` |
| AdoptionsService | `dotnet run --project AdoptionService\AdoptionsService.API --urls http://localhost:5002` | `http://localhost:5002/swagger` |
| HealthService | `dotnet run --project HealthService\HealthService.API --urls http://localhost:5003` | `http://localhost:5003/swagger` |

Рядки підключення: `ConnectionStrings:DogsDatabase`, `ConnectionStrings:AdoptionsDatabase`, `MongoDb:ConnectionString` (можна перевизначити змінними оточення, наприклад `ConnectionStrings__AdoptionsDatabase`).

**Приклад сценарію (Adoptions):**
1. `GET /api/applications?status=Approved` — схвалена заявка зі seed.
2. `POST /api/applications/{id}/agreement` `{ "dogId": "d0000000-0000-0000-0000-000000000002", "agreementNumber": "AGR-2026-0001", "signedBy": "Андрій Мельник" }` — заявка стає `Completed`.
3. `POST /api/applications/{id}/status` `{ "newStatus": "Cancelled" }` — `409 Conflict` (Invalid transition: Completed -> Cancelled).

## 9. AdoptionsDb: процедури і статуси

- **Процедури (6):** `usp_CreateAdopter`, `usp_CreateApplication`, `usp_AddDogToApplication`, `usp_ChangeApplicationStatus` (явна транзакція, `UPDLOCK`, перевірка переходу), `usp_SignAgreement`, `usp_GetApplicationDetails`.
- **Статуси:** `Submitted → UnderReview → Approved → Completed` (`Completed` лише через `usp_SignAgreement`); `Rejected` / `Cancelled` — до `Completed`.
- **Помилки (THROW):** 50001–50003 не знайдено, 50004 недопустимий перехід, 50005 не виконано обов'язкові вимоги, 50006–50010 порушення правил операції, 50020 дублікат email.
- **Конкурентність:** `RowVersion` + `UPDLOCK, HOLDLOCK` у процедурах.

## 10. Індекси (під який запит)

| Індекс | Запит |
|---|---|
| `IX_Dogs_Name_Active` (unique, filtered) | перевірка дубліката імені при створенні собаки |
| `IX_Dogs_BreedId_Status_Active` | список собак породи за статусом |
| `IX_Dogs_KennelId_Active` | собаки у вольєрі |
| `IX_Dogs_Status_Active` | усі доступні для прилаштування |
| `IX_DogFeatures_FeatureId` | усі собаки з характеристикою X |
| `UX_Adopters_Email_Active` | пошук / унікальність заявника за email |
| `IX_Applications_AdopterId_Status` | заявки заявника за статусом |
| `IX_Applications_Status_SubmittedAt` | черга розгляду з пагінацією |
| `IX_ApplicationDogs_DogId` | заявки, де фігурує собака |
| `IX_StatusHistory_ApplicationId_ChangedAt` | історія статусів заявки |
| `IX_AppReq_Unfulfilled` (filtered) | невиконані вимоги |
| `IX_Dogs_Status` (Adoptions) | доступні собаки в локальній копії |
| Mongo `{dogId:1, visitDate:-1}` | візити собаки за часом |
| Mongo `{dogId:1, vaccinatedAt:-1}` | історія вакцинацій |
| Mongo `{nextDueAt:1}` (partial) | прострочені вакцинації |
| Mongo `{visitType:1, visitDate:-1}` | статистика за типом візиту |
| Mongo `{symptoms:1}` (multikey) | пошук за симптомом |

## 11. MongoDB: які прийоми де показано

| Прийом | Де |
|---|---|
| Embedding | `medicalRecords.allergies[]`, `chronicConditions[]`, `notes[]`; `vaccinations.vaccines[]` |
| Reference | `vaccinations.medicalRecordId`, `veterinaryVisits.medicalRecordId`, `relatedVisitId`; `dogId` -> DogsDb (без FK) |
| Гібрид | візит: `medicalRecordId` (reference) + вбудований `dogSnapshot` (знімок) |
| Гнучка схема | `veterinaryVisits`: Checkup (`weightKg`, `temperatureC`), Surgery (`anesthesia`, `operationNotes`), Emergency (`triageLevel`), FollowUp (`relatedVisitId`) |
| Денормалізація | `dogName` у всіх колекціях |
| Validation / Aggregation | `init.js` (`$jsonSchema`), `queries.js` (`$group`, `$lookup`, `$unwind`) |
