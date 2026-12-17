# Receipt recognition — public API

`POST /api/expenses/recognize?tripId=3`, Bearer JWT, multipart/form-data with exactly one `file` part. The caller must be an accepted member of that trip. The required query parameter is an addition to the SRS route to support the agreed membership check; coordinate with frontend and analyst.

Example success (OCR v1.1): `{"suggestedAmount":3450.00,"suggestedTitle":"Ресторан","suggestedCategory":"Food","currency":"RUB"}`. All four keys are returned. Amount and title may be null, but not both; category always Food/Transport/House/Leisure/Other. Currency is a three-letter uppercase ASCII code or null. A positive amount may be returned in any recognized currency or when the currency is unknown. No conversion or RUB inference is performed.

The expense creation API remains RUB-only in this MVP. For `currency: null`, display the recognized amount as a suggestion but require explicit user confirmation that the amount is in RUB, or manual entry of the RUB amount. For a non-RUB code, display the original amount and currency separately and require manual entry of the RUB amount; do not copy the foreign amount to `totalAmount`. Do not automatically create an expense. This public currency field is an additive change to the SRS; coordinate with frontend and analyst. Recognition itself never stores photos; confirmation can persist a thumbnail using the [receipt thumbnail API](RECEIPT_THUMBNAIL.md).

C# validates file length and signature, sends a generated filename and actual detected MIME; Python is responsible for full decoding and dimension/pixel limits before full decode. File limit 10 MiB, total multipart limit 11 MiB. The proxy also limits this route to 11 MiB and permits a 75-second upstream read interval. Requests exceeding host-level limits may be rejected before the controller with framework/proxy-specific 400/413 responses.

Public errors are ProblemDetails: 400 INVALID_RECEIPT_FILE, 404 TRIP_NOT_FOUND, 413 RECEIPT_TOO_LARGE, 415 UNSUPPORTED_RECEIPT_TYPE. Invalid upstream response, no recognition, unavailable service, internal authentication failure and timeout map to 502 OCR_SERVICE_ERROR (per the current ErrorCatalog; safe titles distinguish known cases). A missing or expired user JWT returns 401. The raw internal error message is never forwarded. No retry.

Set `PythonOcr:BaseUrl`, `PythonOcr:ApiKey` and `PythonOcr:TimeoutSeconds` (60, maximum 60) in local User Secrets. Do not invent a port or reuse Places keys. For Compose set `PYTHON_OCR_BASE_URL` to a reachable address from the API container and `PYTHON_OCR_INTERNAL_API_KEY` in the ignored local `.env`; OCR is optional until the real service is deployed. Use protected transport for non-local connections. No database migration required.

## Checks

- Run `dotnet build TTravel.slnx` and `dotnet test TTravel.slnx --no-build`.
- Client tests use a stub HTTP handler; they do not prove model performance or full image decoding.
- With a JWT for an accepted member, use Postman: POST the URL above; Body -> form-data -> key `file`, type File, choose a JPEG/PNG. Do not manually set multipart Content-Type/boundary.
- Before Python is configured, a valid image should yield 502 OCR_SERVICE_ERROR. After configuring the real service, verify 200 with RUB, a non-RUB code, and null currency with a preserved amount; ensure the UI does not silently treat foreign or unknown amounts as RUB. Verify nullable results, rejection of empty results irrespective of category, size and image limits, concurrent recognition, timeouts, user confirmation and separate expense persistence. Test inaccessible trip and no JWT. Check the actual Docker/nginx route too.
