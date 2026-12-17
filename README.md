# EcomAPI — ASP.NET Core E-Commerce REST API (.NET 10)

A production-style E-Commerce REST API built with **ASP.NET Core (.NET 10 / C#)**, **Entity Framework Core + SQLite**, **JWT Authentication with Refresh Token Rotation**, **Role-Based Access Control (RBAC)**, **Atomic Order Checkout with Idempotency**, **Stripe-Style Payments & HMAC-SHA256 Webhooks**, **Swagger OpenAPI**, and an **Interactive Portfolio Playground**.

## Features

- **Authentication & RBAC (`/api/v1/auth`)**
  - PBKDF2-SHA256 password hashing (`100,000` iterations)
  - Short-lived JWT Bearer access tokens (`15` min default)
  - Refresh token rotation with SHA-256 token hashing and **reuse detection** (replaying a rotated token revokes all active refresh tokens for that user)
  - `Customer` and `Admin` roles
- **Product Catalog (`/api/v1/products`)**
  - Search, category filtering, price range (`minPrice`/`maxPrice`), `inStock` filter, sorting (`newest`, `price_asc`, `price_desc`, `rating`, `name`), and pagination
  - Lookup by UUID or slug, category summaries, and Admin-only CRUD with soft deletion
- **Atomic Orders & Idempotency (`/api/v1/orders`)**
  - Transactional stock validation & deduction (rolls back atomically on insufficient stock)
  - `Idempotency-Key` header support (`200 OK` + `X-Idempotent-Replayed: true` on replay)
  - Coupon codes (`SAVE10`, `WELCOME15`), 8% tax, free shipping at `$150+` (otherwise `$12.99`)
  - Order cancellation with atomic inventory restoration, and Admin fulfillment status transitions
- **Payments & Webhooks (`/api/v1/payments`)**
  - Payment intent creation, simulated card confirmation (`succeed` / `fail`), and Admin partial/full refunds
  - Constant-time HMAC-SHA256 webhook signature verification (`X-Webhook-Signature`), `/webhook/sign-demo` helper, and idempotent `WebhookEvents` deduplication
- **Interactive Portfolio Playground & Swagger**
  - Served at `/` (`wwwroot/`) with a live HTTP request/response inspector and JWT claims viewer
  - Swagger OpenAPI UI served at `/swagger`

## Seeded Demo Accounts

| Role | Email | Password |
| :--- | :--- | :--- |
| Admin | `admin@ecomapi.dev` | `Admin@123` |
| Customer | `alex@ecomapi.dev` | `Customer@123` |

## Running Locally

```bash
dotnet run --project src/EcomAPI.Api/EcomAPI.Api.csproj
```

Then open:
- Interactive Playground: `http://localhost:5097/`
- Swagger UI: `http://localhost:5097/swagger`
- Health Endpoint: `http://localhost:5097/api/v1/health`

## Running Tests

```bash
dotnet test EcomAPI.slnx
```
