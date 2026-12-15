# Receipt recognition — public API

`POST /api/expenses/recognize?tripId=3`, Bearer JWT, multipart/form-data with exactly one `file` part. The caller must be an accepted member of that trip. The required query parameter is an addition to the SRS route to support the agreed membership check; coordinate with frontend and analyst.

Example success: `{"suggestedAmount":3450.00,"suggestedTitle":"Ресторан","suggestedCategory":"Food"}`. Amount and title may be null; category always Food/Transport/House/Leisure/Other. The internal currency is validated, not returned. No automatic creation of an expense. Send the reviewed values to the existing expense creation API. No permanent photo/thumbnail storage is implemented in this change; SRS thumbnail scope remains to be resolved.

C# validates file length and signature, sends a generated filename and actual detected MIME; Python is responsible for full decoding and dimension/pixel limits before full decode. File limit 10 MiB, total multipart limit 11 MiB. The proxy also limits this route to 11 MiB and permits a 75-second upstream read interval. Requests exceeding host-level limits may be rejected before the controller with framework/proxy-specific 400/413 responses.

Public errors are ProblemDetails: 400 INVALID_RECEIPT_FILE, 404 TRIP_NOT_FOUND, 413 RECEIPT_TOO_LARGE, 415 UNSUPPORTED_RECEIPT_TYPE. Invalid upstream response, unsupported currency, no recognition, unavailable service, internal authentication failure and timeout map to 502 OCR_SERVICE_ERROR (per the current ErrorCatalog; safe titles distinguish known cases). A missing or expired user JWT returns 401. The raw internal error message is never forwarded. No retry.

Set `PythonOcr:BaseUrl`, `PythonOcr:ApiKey` and `PythonOcr:TimeoutSeconds` (60, maximum 60) in local User Secrets. Do not invent a port or reuse Places keys. For Compose set `PYTHON_OCR_BASE_URL` to a reachable address from the API container and `PYTHON_OCR_INTERNAL_API_KEY` in the ignored local `.env`; OCR is optional until the real service is deployed. Use protected transport for non-local connections. No database migration required.

## Checks

- Run `dotnet build TTravel.slnx` and `dotnet test TTravel.slnx --no-build`.
- Client tests use a stub HTTP handler; they do not prove model performance or full image decoding.
- With a JWT for an accepted member, use Postman: POST the URL above; Body -> form-data -> key `file`, type File, choose a JPEG/PNG. Do not manually set multipart Content-Type/boundary.
- Before Python is configured, a valid image should yield 502 OCR_SERVICE_ERROR. After configuring the real service, verify 200, nullable results, non-RUB failure, size and image limits, concurrent recognition, timeouts, user confirmation and separate expense persistence. Test inaccessible trip and no JWT. Check the actual Docker/nginx route too.
