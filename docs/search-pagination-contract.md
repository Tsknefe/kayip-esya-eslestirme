# Search pagination and campus event dates (Phase 5.20.3)

GET /api/v1/search/reports requires authentication. All results exclude hidden,
non-active and own reports, before pagination.

- Existing clients without page retain an array response and the original
  Elasticsearch text-only path. Date and other filters use the database path.
- Clients with page (1–1000) receive { items, page, pageSize, hasNext }.
  limit remains 1–50 (default 20); portal uses 12. At page 1000 hasNext is false.
- Paged search is database-based, using Turkish-normalized title/location
  substring matching and all supplied filters combined with AND. Ordering is
  CreatedAtUtc descending then Id ascending. It is not Elasticsearch relevance ranking.
- dateFrom/dateTo are optional yyyy-MM-dd campus civil dates at fixed UTC+03:00
  (1900–9998), inclusive by calendar day, based on OccurredAtUtc.
  Internally the upper bound is exclusive at the following midnight.
- Invalid ranges, invalid calendar dates, invalid page/limit and empty searches
  without any filter are rejected. No stored records or schemas are rewritten.
- Offset pagination can shift if records change between requests. No total count
  is returned; one extra row determines hasNext. This is a bounded pilot, not
  a large-scale indexed search solution.
- Photo access still uses the existing authorized shared-image route.
- Deploy the new portal and API together. Older portal clients remain compatible
  with the new API; the new portal requires paginated responses.
