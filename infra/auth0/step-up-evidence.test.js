'use strict';

const test = require('node:test');
const assert = require('node:assert/strict');
const { onExecutePostLogin } = require('./step-up-evidence');

const namespace = 'https://claims.example.invalid/auth/';
function event() {
    return {
        secrets: { STEP_UP_AUDIENCE: 'https://api.example.invalid/', STEP_UP_NAMESPACE: namespace, STEP_UP_CLIENT_IDS: 'admin-client, other-client' },
        resource_server: { identifier: 'https://api.example.invalid/' }, client: { client_id: 'admin-client' },
        transaction: { protocol: 'oidc-basic-profile' }, session: { id: 'session' },
        authentication: { methods: [{ name: 'pwd', timestamp: '2026-12-11T11:59:30.000Z' },
            { name: 'mfa', type: 'otp', timestamp: '2026-12-11T11:59:40.000Z' },
            { name: 'mfa', type: 'webauthn-roaming', timestamp: '2026-12-11T11:59:50.000Z' }] }
    };
}
async function claims(input) {
    const result = {};
    await onExecutePostLogin(input, { accessToken: { setCustomClaim: (name, value) => { result[name] = value; } } });
    return result;
}

test('emits the latest approved provider MFA evidence', async () => {
    assert.deepEqual(await claims(event()), { [namespace + 'mfa_at']: '2026-12-11T11:59:50.000Z',
        [namespace + 'mfa_factor']: 'webauthn-roaming' });
});

test('allows the configured local audience and client only as a pair', async () => {
    const value = event();
    value.secrets.STEP_UP_LOCAL_AUDIENCE = 'https://local-api.example.invalid/';
    value.secrets.STEP_UP_LOCAL_CLIENT_IDS = 'local-client';
    value.resource_server.identifier = value.secrets.STEP_UP_LOCAL_AUDIENCE;
    value.client.client_id = 'local-client';
    assert.equal((await claims(value))[namespace + 'mfa_factor'], 'webauthn-roaming');
    value.client.client_id = 'admin-client';
    assert.deepEqual(await claims(value), {});
    value.resource_server.identifier = value.secrets.STEP_UP_AUDIENCE;
    value.client.client_id = 'local-client';
    assert.deepEqual(await claims(value), {});
    value.client.client_id = 'admin-client';
    assert.equal((await claims(value))[namespace + 'mfa_factor'], 'webauthn-roaming');
});

test('does not emit evidence for unrelated or delegated transactions', async () => {
    const cases = [
        value => { value.resource_server.identifier = 'https://other.invalid/'; },
        value => { value.client.client_id = 'unapproved'; },
        value => { value.transaction.protocol = 'oauth2-refresh-token'; },
        value => { value.session.actor = { sub: 'delegate' }; },
        value => { value.session.session_transfer = {}; },
        value => { value.refresh_token = {}; },
        value => { delete value.session; },
        value => { value.authentication.methods = [{ name: 'mfa', type: 'phone', timestamp: '2026-12-11T11:59:50.000Z' }]; },
        value => { value.authentication.methods = [{ name: 'mfa', type: 'otp', timestamp: 'invalid' }]; },
        value => { value.authentication.methods = [{ name: 'mfa', type: 'otp', timestamp: '2026-02-31T11:59:50.000Z' }]; },
        value => { value.authentication.methods = [{ name: 'mfa', type: 'otp', timestamp: '0' }]; },
        value => { delete value.authentication; }
    ];
    for (const change of cases) {
        const value = event();
        change(value);
        assert.deepEqual(await claims(value), {});
    }
});

test('rejects malformed configuration without revealing it', async () => {
    for (const change of [
        value => { delete value.secrets.STEP_UP_NAMESPACE; },
        value => { value.secrets.STEP_UP_NAMESPACE = 'http://claims.example.invalid/'; },
        value => { value.secrets.STEP_UP_NAMESPACE = 'https://user:password@claims.example.invalid/'; },
        value => { value.secrets.STEP_UP_CLIENT_IDS = ' , '; },
        value => { value.secrets.STEP_UP_AUDIENCE = ''; },
        value => { value.secrets.STEP_UP_LOCAL_AUDIENCE = 'local-api'; },
        value => { value.secrets.STEP_UP_LOCAL_CLIENT_IDS = 'local-client'; },
        value => { value.secrets.STEP_UP_LOCAL_AUDIENCE = 'local-api'; value.secrets.STEP_UP_LOCAL_CLIENT_IDS = ' , '; }
    ]) {
        const value = event();
        change(value);
        await assert.rejects(() => claims(value), { message: 'Invalid step-up Action configuration.' });
    }
});
