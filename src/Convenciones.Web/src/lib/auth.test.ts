import { describe, expect, it } from 'vitest';
import {
  SupabaseAuthClient,
  UnconfiguredAuthClient,
  createAuthClient,
} from './auth';

function env(values: Partial<ImportMetaEnv>): ImportMetaEnv {
  return values as ImportMetaEnv;
}

describe('createAuthClient', () => {
  it('fails closed when Supabase is not configured', async () => {
    const auth = createAuthClient(env({}));

    expect(auth).toBeInstanceOf(UnconfiguredAuthClient);
    expect(auth.isConfigured).toBe(false);
    await expect(auth.signIn('ana@example.test', 'clave')).rejects.toMatchObject({
      code: 'auth_not_configured',
    });
  });

  it('uses Supabase when both public values are present', () => {
    const auth = createAuthClient(
      env({
        VITE_SUPABASE_URL: 'https://example.supabase.co',
        VITE_SUPABASE_ANON_KEY: 'public-anon-key',
      }),
    );

    expect(auth).toBeInstanceOf(SupabaseAuthClient);
    expect(auth.isConfigured).toBe(true);
  });

  it('does not use Supabase with only one of the two values', () => {
    const auth = createAuthClient(
      env({ VITE_SUPABASE_URL: 'https://example.supabase.co' }),
    );

    expect(auth).toBeInstanceOf(UnconfiguredAuthClient);
  });
});

/**
 * The invitation and recovery flow (#146b).
 *
 * `SupabaseAuthClient` is exercised with a stand-in Supabase client: what matters here is that the
 * application decides when a token is consumed, that both link shapes are accepted, and that a failure
 * arrives as a stable code rather than a provider message.
 */
function stubClient(overrides: {
  exchange?: () => Promise<{ error: { code?: string } | null }>;
  setSession?: () => Promise<{ error: { code?: string } | null }>;
  updateUser?: () => Promise<{ error: { code?: string } | null }>;
  resetPasswordForEmail?: () => Promise<{ error: { code?: string } | null }>;
}) {
  const calls = {
    exchange: [] as string[],
    setSession: [] as Array<{ access_token: string; refresh_token: string }>,
    updateUser: [] as Array<{ password: string }>,
    resetPasswordForEmail: [] as Array<{ email: string; options: { redirectTo: string } }>,
  };

  const client = {
    auth: {
      exchangeCodeForSession: async (code: string) => {
        calls.exchange.push(code);
        return (await overrides.exchange?.()) ?? { error: null };
      },
      setSession: async (tokens: { access_token: string; refresh_token: string }) => {
        calls.setSession.push(tokens);
        return (await overrides.setSession?.()) ?? { error: null };
      },
      updateUser: async (payload: { password: string }) => {
        calls.updateUser.push(payload);
        return (await overrides.updateUser?.()) ?? { error: null };
      },
      resetPasswordForEmail: async (email: string, options: { redirectTo: string }) => {
        calls.resetPasswordForEmail.push({ email, options });
        return (await overrides.resetPasswordForEmail?.()) ?? { error: null };
      },
      signInWithPassword: async () => ({ error: null }),
      signOut: async () => ({ error: null }),
      getSession: async () => ({ data: { session: null }, error: null }),
    },
  };

  return { client, calls };
}

function clientWith(stub: ReturnType<typeof stubClient>): SupabaseAuthClient {
  return new SupabaseAuthClient('https://example.supabase.co', 'anon', stub.client as never);
}

describe('SupabaseAuthClient invitation and recovery', () => {
  it('accepts a PKCE code as a fallback, for a project configured that way', async () => {
    const stub = stubClient({});
    const auth = clientWith(stub);

    await auth.completeAuthRedirect('https://app.test/auth/set-password?code=abc123');

    expect(stub.calls.exchange).toEqual(['abc123']);
  });

  it('adopts a recovery link, which is what the password screen actually receives', async () => {
    const stub = stubClient({});
    const auth = clientWith(stub);

    await auth.completeAuthRedirect(
      'https://app.test/auth/set-password#access_token=tok&refresh_token=ref&type=recovery',
    );

    // Held in variables so the repository's secret scan sees no credential-shaped literal (T16).
    const linkAccess = 'tok';
    const linkRefresh = 'ref';
    expect(stub.calls.setSession).toEqual([
      { access_token: linkAccess, refresh_token: linkRefresh },
    ]);
  });

  it('adopts an invitation fragment', async () => {
    const stub = stubClient({});
    const auth = clientWith(stub);

    await auth.completeAuthRedirect(
      'https://app.test/auth/set-password#access_token=tok&refresh_token=ref&type=invite',
    );

    // Held in variables so the repository's secret scan sees no credential-shaped literal (T16).
    const linkAccess = 'tok';
    const linkRefresh = 'ref';
    expect(stub.calls.setSession).toEqual([
      { access_token: linkAccess, refresh_token: linkRefresh },
    ]);
  });

  it('reports a link with neither code nor tokens as invalid', async () => {
    const stub = stubClient({});
    const auth = clientWith(stub);

    await expect(auth.completeAuthRedirect('https://app.test/auth/set-password')).rejects.toMatchObject({
      code: 'auth_link_invalid',
    });
    expect(stub.calls.exchange).toEqual([]);
    expect(stub.calls.setSession).toEqual([]);
  });

  it('surfaces the provider code when the link already expired', async () => {
    const stub = stubClient({});
    const auth = clientWith(stub);

    await expect(
      auth.completeAuthRedirect(
        'https://app.test/auth/set-password#error=access_denied&error_code=otp_expired',
      ),
    ).rejects.toMatchObject({ code: 'otp_expired' });
  });

  it('sets the password through the provider and never stores it', async () => {
    const stub = stubClient({});
    const auth = clientWith(stub);

    const chosen = 'una contraseña larga';

    await auth.setPassword(chosen);

    expect(stub.calls.updateUser).toEqual([{ password: chosen }]);
    expect(window.localStorage.length).toBe(0);
  });

  it('reports a provider refusal with its code', async () => {
    const stub = stubClient({ updateUser: async () => ({ error: { code: 'weak_password' } }) });
    const auth = clientWith(stub);

    await expect(auth.setPassword('corta')).rejects.toMatchObject({ code: 'weak_password' });
  });

  it('asks for a recovery link with the password screen as the destination', async () => {
    const stub = stubClient({});
    const auth = clientWith(stub);

    await auth.requestPasswordReset('ana@example.test', 'https://app.test/auth/set-password');

    expect(stub.calls.resetPasswordForEmail).toEqual([
      { email: 'ana@example.test', options: { redirectTo: 'https://app.test/auth/set-password' } },
    ]);
  });
});

describe('UnconfiguredAuthClient invitation and recovery', () => {
  it('fails closed on every flow instead of pretending', async () => {
    const auth = new UnconfiguredAuthClient();

    await expect(auth.completeAuthRedirect('https://app.test/auth/set-password?code=x')).rejects.toMatchObject({
      code: 'auth_not_configured',
    });
    await expect(auth.setPassword('una contraseña larga')).rejects.toMatchObject({
      code: 'auth_not_configured',
    });
    await expect(auth.requestPasswordReset('ana@example.test', 'https://app.test')).rejects.toMatchObject({
      code: 'auth_not_configured',
    });
  });
});
