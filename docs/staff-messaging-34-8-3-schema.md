# Adim 34.8.3: Staff messaging persistence model

This step adds provider-specific EF Core migrations for two private tables:
`PickupConversations` and `PickupConversationMessages`.

- One conversation per requester and pickup point is enforced by a unique index.
- The sender and requester reference existing `Users` records; the location references `PickupLocations`.
- All foreign keys use restrictive deletes to avoid silently erasing conversations.
- Messages are limited to 500 UTF-16 characters in domain rules, with an EF max-length constraint.
- The model records UTC timestamps. APIs must enforce UTC input and never let clients supply identity or privileged fields.
- No message API, permissions or data deletion/retention mechanism is provided by this migration step.
- Message body is plaintext in the database in this prototype; do not claim end-to-end encryption.
- Real-world use requires retention policy, content safeguards, consent/notice, incident response and privacy review.

To prepare the model on a fresh development checkout, first install Adim 34.8.2.
This step runs `dotnet ef migrations add` for each context; **it does not run `database update`**.
Inspect the generated SQLite/PostgreSQL migrations before any real database deployment.
