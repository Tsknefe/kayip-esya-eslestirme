# Architecture: MVP

- `src/KayipEsya.Api/Program.cs`: dependency injection, JWT, Swagger, HTTP route setup.
- `Data/AppDbContext.cs`: EF Core SQLite mapping (dev `EnsureCreated` only).
- `Models/Entities.cs`: `AppUser`, `ItemReport`, enums.
- `Contracts`: request / response DTOs; users' private data is never returned in candidate previews.
- `Endpoints`: register, login, own reports, match lookup.
- `Services/MatchingService.cs`: explainable category / color / brand / location / title / time scoring.
- `tests/KayipEsya.Tests`: deterministic scoring unit tests.

API versions: `/api/v1`. Proposed future: formal EF migrations, ownership verification workflow, email verification, rate-limits, logging/observability, PostgreSQL, attachment storage and privacy review.
