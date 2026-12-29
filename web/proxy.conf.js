// Sends /api to the Evidence API, so the browser only ever talks to one origin and no CORS is needed.
// Under the AppHost, Aspire injects the API address because the app references it. It comes in two spellings:
// services__evidence-api__http__0 (the hyphen is not valid in a shell variable name, so `sh -c` drops it before it
// reaches ng) and EVIDENCE_API_HTTP (which survives). Outside the AppHost, set EVIDENCE_API_URL.
const target =
  process.env['EVIDENCE_API_HTTPS'] ||
  process.env['EVIDENCE_API_HTTP'] ||
  process.env['services__evidence-api__https__0'] ||
  process.env['services__evidence-api__http__0'] ||
  process.env['EVIDENCE_API_URL'] ||
  'http://localhost:5080';

module.exports = {
  '/api': {
    target,
    secure: false,
    changeOrigin: true,
    // Uploads can be large and the AI analysis can take minutes.
    timeout: 600000,
    proxyTimeout: 600000,
  },
};
