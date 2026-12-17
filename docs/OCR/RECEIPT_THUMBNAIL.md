# Receipt thumbnails — public API

The OCR route remains unchanged: recognition does not create an expense or attach an image. An expense can be confirmed manually (with or without OCR). The user's confirmed RUB amount and splits remain authoritative.

## Confirm an expense

`POST /api/trips/{tripId}/expenses`, Bearer JWT.

- Without a receipt: existing `application/json` body, unchanged response.
- With a receipt: `multipart/form-data`, exactly two parts:
  - `expense`: a **text** field containing the JSON for the existing CreateExpenseRequest. Do not send it as a file.
  - `file`: one JPEG/PNG receipt file (do not send a thumbnail URL or the OCR result).
- Both variants return HTTP 201 `{"expenseId":42}`. The user must be an accepted member; payer and split members are validated as before. If image validation, thumbnail generation or database persistence fails, expense, splits, thumbnail and expense log are not committed.
- If the user cancels or only recognizes a receipt, there is no attachment.

Example frontend request (the client supplies the multipart boundary):

```javascript
const form = new FormData();
form.append("expense", JSON.stringify({
  paidByMemberId: 1,
  title: "Кафе",
  category: "Food",
  totalAmount: 413.70,
  splitMode: "Equal",
  memberIds: [1, 2]
}));
form.append("file", receiptFile);
const response = await fetch(`/api/trips/${tripId}/expenses`, {
  method: "POST",
  headers: { Authorization: `Bearer ${token}` },
  body: form
});
```

Actual file contents are decoded, regardless of filename. Limits: input 10 MiB, total multipart 11 MiB, JSON text 64 KiB, image 20 million pixels, maximum 10,000 pixels per dimension; single frame only. JPEG thumbnail, at most 800 pixels on either side (no upscaling), at most 256 KiB. Orientation applied before resize, transparent areas flattened against white, output metadata omitted. The original image is not persisted; the attachment does not depend on the OCR provider. SkiaSharp 4.159.0 (MIT) is used for cross-platform decoding and encoding. The matching Linux native assets package supports the API Docker image.

## Read the expense and its thumbnail

`GET /api/trips/{tripId}/expenses` returns the existing list with one additional property per expense:

```json
{
  "receiptThumbnailUrl": "/api/trips/3/expenses/42/receipt"
}
```

The property is explicitly `null` for an expense without a thumbnail (including pre-migration expenses). No image bytes are included in the expense list.

`GET /api/trips/{tripId}/expenses/{expenseId}/receipt` returns HTTP 200 and `Content-Type: image/jpeg` with the thumbnail bytes. This is not a public static file: the user needs a valid JWT and Accepted membership of the expense's trip. The query checks both IDs and membership together. If the trip/expense/thumbnail is absent or not accessible, the same 404 is returned. Responses are not cacheable.

Frontend: request the URL with Authorization, read the successful response as a Blob, create an object URL for the image, revoke it on replacement/unmount. Do not put the bearer token in the URL or use a bare img src against the protected API route. Handle 404/401 without blocking the expense list.

## Error codes

Existing expense validation and access codes remain unchanged. Attachment-specific errors:

| status | code | meaning |
| --- | --- | --- |
| 400 | INVALID_RECEIPT_FILE | Missing, empty, corrupt or animated file, invalid multipart file parts |
| 413 | RECEIPT_TOO_LARGE | Image/file exceeds allowed limits |
| 415 | UNSUPPORTED_RECEIPT_TYPE | Not JPEG/PNG |
| 500 | RECEIPT_THUMBNAIL_ERROR | Unable to generate a valid thumbnail; no expense created |
| 404 | RECEIPT_NOT_FOUND | Missing or inaccessible thumbnail |

The latter two codes need to be recorded in ErrorCatalog. Framework/proxy request-size/multipart rejections can occur before the controller; frontend must handle their status even if no ProblemDetails code is present.

## Migration and deployment

`20261217160000_AddExpenseReceiptThumbnail` adds nullable `expenses.receipt_thumbnail` (PostgreSQL bytea), constrained to 1–262144 bytes for non-null values. The previous nullable `receipt_photo_url` column is left untouched for compatibility. No filesystem/object-store dependency. The existing expense transaction persists the thumbnail with the expense, splits and log. Docker's migrator applies the migration before the new API is launched.

Nginx: expense route has the same 11 MiB body limit as recognition. Rebuild API/migrator and reload/rebuild web proxy.

## Acceptance checks

1. Existing JSON expense (equal and custom splits): 201, null thumbnail URL.
2. OCR preview without confirmation: no new expense or image.
3. Multipart JPEG/PNG valid expense: 201, accepted member can read list and fetch JPEG, including after reload. Original image is not persisted.
4. Unknown/foreign OCR currency follows the existing confirmation rules. Saving uses the user-reviewed RUB amount.
5. Empty, corrupt, non-image, too large, missing/duplicate parts or invalid expense: error, expense list, balance and logs unchanged.
6. No JWT: 401. Wrong trip, nonmember, Pending/Declined invite, missing thumbnail: 404. An accepted member other than creator can fetch the image.
7. DB-write failure: rollback. Test against the migrated GroupTravels_Test DB.
8. Test the real web proxy with a file larger than 1 MiB and smaller than/at the agreed 10 MiB file limit; verify host-level oversize rejection. Check /openapi/v1.json includes both request content types for the POST route.

For local verification: `dotnet build TTravel.slnx`, apply the migration to the appropriate local and test databases, then `dotnet test TTravel.slnx --no-build`.
