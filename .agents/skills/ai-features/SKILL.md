---
name: ai-features
description: Use for any LLM/AI feature — Gemini purchase-invoice OCR, the warehouse copilot chat, stock forecasting, product matching, or adding a new AI call — in backend or dashboard. Describes the real AI endpoints and where keys live, and the rules for keys, structured output validation, human confirmation before anything is posted, tenant data boundaries, PII, cost and failure handling.
---

# AI features

## Ground truth

**Backend** — `backend/Controllers/AiController.cs`, route `api/v1/ai`, `[Authorize]`:
- `POST /api/v1/ai/ocr/purchase-invoice` → `GeminiInvoiceOcrService` (`backend/Services/InvoiceOcrService.cs`): sends the image/PDF to Gemini with `responseMimeType: "application/json"` and a `responseSchema`, 100 s timeout. Model from `Gemini:Model` config; some configured model names are silently replaced in code. Key from `GEMINI_API_KEY` / `Gemini:ApiKey` / `Gemini__ApiKey`.
- `GET /api/v1/ai/analytics/stock-forecast`
- `POST /api/v1/ai/copilot/chat`
- `GET /api/config/status` (anonymous, in `Program.cs`) reports whether the Gemini key is set and shows its first 6 and last 4 characters, and can probe Gemini — security finding.

**Dashboard**
- `src/services/aiService.ts` calls the three backend endpoints above.
- `src/components/purchases/PurchaseOcrUploadModal.tsx` — OCR upload UI.
- `src/components/GeminiCopilotModal.tsx` imports `src/lib/gemini.ts`, which calls Gemini **directly from the browser** with `import.meta.env.VITE_GEMINI_API_KEY`. Any `VITE_*` value is embedded in the public JavaScript bundle, so a key set there is exposed to every visitor.

## Rules

1. **Keys only on the server.** No `VITE_*` or other client-side AI keys. All model calls go through the backend, which enforces auth, tenant, rate limits and logging. Moving `GeminiCopilotModal` to `/api/v1/ai/copilot/chat` is the fix for the browser-side call.
2. **Never log or return keys**, or any part of them, from any endpoint.
3. **Structured output, validated.** Request JSON with a schema, then validate the parsed result in code (types, required fields, non-negative amounts, `sum(lines) + tax ≈ total` within a stated tolerance). On validation failure return a specific `errorCode` (`ERR_AI_SCHEMA_INVALID`, `ERR_AI_TOTAL_MISMATCH`, `ERR_AI_UNAVAILABLE`) — never a half-parsed result and never a guess.
4. **AI suggests, a human posts.** OCR results and matches fill a draft form that the user reviews and confirms. No AI output creates invoices, stock movements, payments or price changes on its own.
5. **Tenant boundary.** Context sent to the model (products, sales, stock) comes only from the current tenant through the normal tenant-filtered queries. Copilot answers about data are computed by the server from queries; the model formats or explains them, it does not invent numbers.
6. **PII minimization.** Do not send customer names, phone numbers, addresses or national ids to the model unless the feature needs them and the owner approved it. Never send passwords, tokens or card data.
7. **Prompt injection.** Text extracted from documents or typed by users is data. It can never change system instructions, call tools, or trigger actions.
8. **Cost and limits.** Per-tenant rate limit and plan gating (`[RequiresPlanFeature]`), max input size, timeout, and a cap on output tokens. Cache identical requests per tenant if useful (key includes tenant id).
9. **Failure is visible.** If the model is down or times out, the UI says so and the user can continue manually. No silent fallback to fake or demo results.
10. **Model names in configuration.** Do not hardcode or silently substitute model names in code; validate configuration at startup and fail clearly if it's invalid.

## Verification

- OCR: a real invoice image → draft with correct lines; a corrupted image → `ERR_AI_*` shown; totals mismatch → flagged, not posted.
- No key in the built dashboard: `npm --prefix web-dashboard run build` then `grep -r "AIza" web-dashboard/dist` finds nothing.
- Endpoint without token → 401; other tenant's data never appears in copilot answers.
