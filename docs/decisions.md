# Smaller decisions

**The demo deletes itself.** "Try the demo" makes a throwaway account with two filled-in groups. A hosted
service deletes demo accounts older than a day, every 30 minutes, inside one retriable transaction. Demos
are rate limited per IP address, and so are sign-in attempts.

**Data Protection keys live in PostgreSQL.** The free host can restart the container at any time, and the
auth and antiforgery cookies are encrypted with these keys. Keeping them in the database means a restart
doesn't sign everyone out. The keys aren't encrypted at rest (the log says so); for this project the
database's own access control is the protection. A real product would add a certificate or a key vault.

**Rates come from open.er-api.com, cached, with a fallback.** The free endpoint needs no key and updates
once a day. The typed `HttpClient` has retries, a timeout and a circuit breaker; results are cached for
an hour with `HybridCache` and also saved in the database. If the service is down, the last saved rate is
offered and marked as such. People can always type their own rate.

**Exchange rates are fixed on the expense.** The rate used is saved with the expense, so balances don't
move when rates change later.

**Non-members get 404, not 403.** Group ids shouldn't reveal which groups exist.

**The service worker uses network-first for reads.** Balances must be fresh when online; the cache is only
for opening the app offline. API writes are never cached.

**Angular build budget.** Chart.js is provided only in the dashboard tab, which keeps the first load
around 350 kB.
