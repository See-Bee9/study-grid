/**
 * Auth0 post-login Action: "studyGridSchoolOnly".
 * Kept here so the deployed source is reviewable in version control.
 *
 * The tenant is shared with obxbeachbirds, so this Action does nothing for any other application.
 * For Study Grid it:
 *   1. refuses anyone whose email isn't in an allowed school domain (admins listed in the
 *      ADMIN_EMAILS secret are the only exception),
 *   2. refuses unverified emails, except from the school's own enterprise connection,
 *   3. adds namespaced email / email_verified / name claims to the access token, which the
 *      .NET API reads (and checks again, so a broken Action can't open the site).
 *
 * Secrets (Actions > this action > Secrets):
 *   STUDY_GRID_CLIENT_IDS  comma-separated: the web app's client id, later the MCP connector's
 *   ALLOWED_DOMAINS        e.g. "ortn.edu"
 *   ADMIN_EMAILS           comma-separated personal admin addresses (may be empty)
 */
exports.onExecutePostLogin = async (event, api) => {
  const list = (s) => (s || '').split(',').map((x) => x.trim().toLowerCase()).filter(Boolean);
  if (!list(event.secrets.STUDY_GRID_CLIENT_IDS).includes((event.client.client_id || '').toLowerCase())) return;

  const email = (event.user.email || '').toLowerCase();
  const domain = email.split('@')[1] || '';
  const isAdmin = list(event.secrets.ADMIN_EMAILS).includes(email);
  const inSchool = list(event.secrets.ALLOWED_DOMAINS).includes(domain);

  if (!isAdmin && !inSchool) {
    api.access.deny('Study Grid is only for school accounts. Please sign in with your school email.');
    return;
  }

  // Microsoft (waad) and Google Workspace connections vouch for the address themselves.
  const enterprise = ['waad', 'google-apps', 'adfs', 'samlp', 'oidc'].includes(event.connection.strategy);
  const verified = event.user.email_verified === true || (inSchool && enterprise);
  if (!isAdmin && !verified) {
    api.access.deny('Please verify your school email address, then sign in again.');
    return;
  }

  const ns = 'https://jmsgameguides.net/';
  api.accessToken.setCustomClaim(`${ns}email`, email);
  api.accessToken.setCustomClaim(`${ns}email_verified`, verified);
  api.accessToken.setCustomClaim(`${ns}name`, event.user.name || email);
};
