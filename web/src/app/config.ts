/**
 * Where the identity provider lives. Keycloak runs on a fixed port in the AppHost (8080) because the token issuer
 * has to be the same URL the API uses to fetch the signing keys. The client is public and uses the code flow with PKCE:
 * there is no secret in the browser.
 */
export const authConfig = {
  authority: 'http://localhost:8080/realms/custodychain',
  clientId: 'custodychain-web',
  scope: 'openid profile',
};

/** Business roles, as the realm names them (they arrive in the access token's `roles` claim). */
export const Roles = {
  Investigator: 'Investigator',
  Custodian: 'Custodian',
  Auditor: 'Auditor',
} as const;
export type Role = (typeof Roles)[keyof typeof Roles];
