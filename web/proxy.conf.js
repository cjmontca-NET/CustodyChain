// Sends /api to the Evidence API, so the browser only ever talks to one origin and no CORS is needed.
// Under the AppHost, Aspire injects the API address (services__evidence-api__http__0) because the app references it.
const target =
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
