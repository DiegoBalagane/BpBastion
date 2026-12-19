# BP Bastion

A home blood-pressure tracker: measurements taken at fixed times of day, automatic analysis, anomaly detection and a PDF report for a doctor. Built as a modular monolith on .NET 10 with SQL Server, RabbitMQ and a React frontend.

> The name is unrelated to Azure Bastion.

## Status

Early development. Stage 0 (bootstrap) only: solution layout, build configuration, CI and local infrastructure (SQL Server, RabbitMQ, Mailpit, Aspire Dashboard).

## Getting started

Requirements: .NET 10 SDK, Docker.

```
dotnet build -c Release
cp deploy/.env.example deploy/.env   # then replace the placeholders
docker compose -f deploy/docker-compose.yml --env-file deploy/.env up -d
```

## Privacy

Blood pressure is health data. This repository contains synthetic data only; real measurements stay local and are git-ignored. Logs contain identifiers, never measurement values.

## Disclaimer

The information is indicative only. The application is not a medical device and is not intended for diagnosis. Consult a doctor for health decisions.

**Zastrzeżenie:** Informacje mają charakter orientacyjny. Aplikacja nie jest wyrobem medycznym i nie służy do diagnozy. Decyzje zdrowotne konsultuj z lekarzem.

## License

See [LICENSE](LICENSE).
