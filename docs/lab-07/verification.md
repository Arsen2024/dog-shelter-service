# Перевірка Лаб. 07

Платформу перевірено через AppHost, Docker Desktop і Aspire Dashboard. Команди для відтворення сценаріїв наведено в [README](../../README.md#лаб-07--стійкість-метрики-та-health-checks).

| Сценарій | Результат |
|---|---|
| Запуск AppHost | Усі 11 ресурсів отримали статус Running. |
| Зупинка `health-api` | Сім запитів до нової картки заявки повернули HTTP 200 з даними каталогу і `warnings` від `health-api`. gRPC виконав одну повторну спробу для кожного з перших чотирьох викликів. Після четвертого виклику Polly зафіксував `OnCircuitOpened`. |
| Readiness при зупиненому HealthService | Aggregator повернув HTTP 503 з `health-api-grpc: Unhealthy`. Gateway повернув HTTP 503, а Polly зафіксував `OnRetry` для HTTP-перевірки агрегатора. |
| Зупинка Redis | DogsService, Aggregator і Gateway повернули HTTP 200 і readiness `Degraded`. Некешований GET картки собаки пройшов через SQL Server. Aggregator зібрав повну картку через gRPC після відновлення HealthService, поки Redis залишався вимкненим. |
| Зупинка SQL Server | DogsService `/health/live` повернув 200 за 48 мс. `/health/ready` повернув 503 з `dogs-sql: Unhealthy`. |
| Зупинка MongoDB | HealthService `/health/live` повернув 200. `/health/ready` повернув 503 з `mongodb: Unhealthy`. |
| Бізнес-метрики | Два POST-запити повернули 201. У метриці `adoptions.created` з тегом `application.status=Submitted` зафіксовано значення 2. |
| Відновлення | Після запуску Redis, SQL Server, MongoDB і HealthService всі 11 ресурсів знову перейшли в Running. У метриці Polly є `OnCircuitHalfOpened` і `OnCircuitClosed`. |
| Gateway у Production | `/health/live` і `/health/ready` повернули 200. Псевдонім `/health` повернув 404. |

## Повтори, таймаути та траси

| Запит до агрегатора при вимкненому HealthService | 1 | 2 | 3 | 4 | 5 | 6 | 7 |
|---|---:|---:|---:|---:|---:|---:|---:|
| Тривалість HTTP-запиту через Gateway, мс | 1966 | 1617 | 1564 | 1570 | 14 | 15 | 14 |

У трасі `90ce137735ff4fe688c5a17981ffa5bc` на першому запиті видно дві спроби `GetMedicalSummary` приблизно по 750–790 мс та span `gRPC retry`. Збирання картки в агрегаторі тривало 1,81 с. Метрика `resilience.polly.strategy.attempt.duration` описує окремі HTTP-спроби. `resilience.polly.pipeline.duration` для логічного пайплайна `health-api` охоплює RPC разом із нативним повтором і backoff. Після розмикання логічний пайплайн швидко відхиляє виклик, а агрегатор формує часткову відповідь.

У трасі `d4f27ac9b77643ba9ca8dae6a061873a` запит з `CorrelationId=lab07-final-redis-fallback` містить `Read catalog cache` і SQL-span до `DogsDatabase`.

## Скріни

- [Усі ресурси в стані Running](resources.jpg)
- [Нативні gRPC-повтори HealthService](grpc-retry.jpg)
- [Подія Polly OnCircuitOpened](circuit-breaker.jpg)
- [Метрика Polly з фільтрами OnCircuitOpened і health-api](polly-events.jpg)
- [Метрика adoptions.created із тегом Submitted](application-metric.jpg)
- [Readiness DogsService зі статусом Redis Degraded](redis-degraded.jpg)
