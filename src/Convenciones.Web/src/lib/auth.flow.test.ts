import { describe, expect, it, vi } from 'vitest';

const mocks = vi.hoisted(() => ({
  createClient: vi.fn((_url: string, _key: string, _options?: unknown) => ({ auth: {} })),
}));

vi.mock('@supabase/supabase-js', () => ({ createClient: mocks.createClient }));

// Imported after the mock so the constructor gets the stub.
import { SupabaseAuthClient } from './auth';

interface AuthOptions {
  auth?: { flowType?: string; persistSession?: boolean; detectSessionInUrl?: boolean };
}

/**
 * The flow is a decision, not an implementation detail, so it gets its own assertion (#146).
 *
 * With PKCE the recovery link carries a `code` that can only be exchanged on the tab that asked for it,
 * in the same session. This client keeps nothing between tabs (`persistSession: false`), so opening the
 * email in a new tab — or on another device, which is the normal case — failed with `otp_expired` or a
 * missing verifier. The implicit flow returns the tokens in the fragment, which any tab can adopt, and
 * it is the shape the server already mints for an invitation.
 */
describe('SupabaseAuthClient flow', () => {
  it('uses the implicit flow, and still keeps tokens out of storage and out of the URL parser', () => {
    mocks.createClient.mockClear();

    new SupabaseAuthClient('https://example.supabase.co', 'anon');

    const options = mocks.createClient.mock.calls[0]?.[2] as AuthOptions | undefined;

    expect(options?.auth?.flowType).toBe('implicit');
    expect(options?.auth?.persistSession).toBe(false);
    expect(options?.auth?.detectSessionInUrl).toBe(false);
  });
});
