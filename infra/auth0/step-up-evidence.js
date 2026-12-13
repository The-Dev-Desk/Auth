'use strict';

exports.onExecutePostLogin = async (event, api) => {
    const audience = event.secrets?.STEP_UP_AUDIENCE;
    const namespace = event.secrets?.STEP_UP_NAMESPACE;
    const configuredClients = event.secrets?.STEP_UP_CLIENT_IDS;
    let claimUri;
    try {
        claimUri = new URL(namespace);
    } catch (error) {
        if (!(error instanceof TypeError)) throw error;
        throw new Error('Invalid step-up Action configuration.');
    }
    if (typeof audience !== 'string' || !audience.trim() || typeof configuredClients !== 'string' ||
        !configuredClients.trim() || claimUri.protocol !== 'https:' || claimUri.username || claimUri.password ||
        claimUri.search || claimUri.hash || !namespace.endsWith('/') || claimUri.href !== namespace) {
        throw new Error('Invalid step-up Action configuration.');
    }
    const clients = configuredClients.split(',').map(value => value.trim()).filter(Boolean);
    if (!clients.length) throw new Error('Invalid step-up Action configuration.');
    if (event.resource_server?.identifier !== audience || !clients.includes(event.client?.client_id) ||
        event.transaction?.protocol !== 'oidc-basic-profile' || !event.session?.id || event.session.actor ||
        event.session.session_transfer || event.refresh_token) return;

    const allowed = new Set(['otp', 'webauthn-platform', 'webauthn-roaming']);
    const methods = Array.isArray(event.authentication?.methods) ? event.authentication.methods : [];
    let selected;
    for (const method of methods) {
        if (method?.name !== 'mfa' || !allowed.has(method.type) || typeof method.timestamp !== 'string') continue;
        if (!/^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}\.\d{3}Z$/.test(method.timestamp)) continue;
        const timestamp = Date.parse(method.timestamp);
        if (Number.isFinite(timestamp) && new Date(timestamp).toISOString() === method.timestamp &&
            (!selected || timestamp > selected.timestamp))
            selected = { timestamp, type: method.type };
    }
    if (!selected) return;
    api.accessToken.setCustomClaim(namespace + 'mfa_at', new Date(selected.timestamp).toISOString());
    api.accessToken.setCustomClaim(namespace + 'mfa_factor', selected.type);
};
