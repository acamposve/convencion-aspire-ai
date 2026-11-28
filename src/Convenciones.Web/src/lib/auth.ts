import { createClient, type SupabaseClient } from '@supabase/supabase-js';
import { AuthError } from './errors';

/**
 * The authentication boundary the application depends on.
 *
 * The real implementation is Supabase Auth. Tests and local development supply an in-memory
 * stand-in, so no test needs a Supabase project and no token is ever written to browser storage.
 *
 * Since #146b the boundary also covers the two flows the application now owns: consuming an
 * invitation or recovery link, and setting the password of the temporary session that link creates.
 * The application still never stores a password — it hands it to the provider and forgets it.
 */
export interface AuthClient {
  readonly isConfigured: boolean;
  signIn(email: string, password: string): Promise<void>;
  /** Development-only path: accept a token already minted for a real API account. */
  signInWithToken?(token: string): Promise<void>;
  signOut(): Promise<void>;
  getAccessToken(): Promise<string | null>;

  /**
   * Consumes an invitation or recovery link: adopts the tokens of the fragment, or exchanges a PKCE
   * `code` if the project ever mints one. Throws `auth_link_invalid` when the URL carries neither.
   */
  completeAuthRedirect(url: string): Promise<void>;

  /** Sets the password of the session that link created. The password is not kept anywhere. */
  setPassword(password: string): Promise<void>;

  /**
   * Sends a recovery link. Resolves even when the address has no account, so the screen cannot be used
   * to discover which addresses exist.
   */
  requestPasswordReset(email: string, redirectTo: string): Promise<void>;
}

/**
 * Supabase Auth adapter.
 *
 * `persistSession: false` is deliberate: the access and refresh tokens stay in memory, so there is
 * nothing in `localStorage` for an XSS to read. The cost is that a page reload signs the user out;
 * the security model prefers that to a stored token.
 *
 * `flowType: 'implicit'` is deliberate too, and it is what makes email links work. With PKCE the
 * recovery link carries a `code` that can only be exchanged on the browser tab that requested it, in
 * the same session — and this client keeps nothing between tabs by design (`persistSession: false`),
 * so opening the email in a new tab or on another device failed. The implicit flow returns the tokens
 * in the fragment, which any tab can adopt, and it is the shape the server already mints for an
 * invitation (`POST /invite` sends no `code_challenge`). A `?code=` is still accepted for a project
 * configured for PKCE; it is the fallback now, not the road.
 */
export class SupabaseAuthClient implements AuthClient {
  readonly isConfigured = true;
  private readonly client: SupabaseClient;

  constructor(url: string, anonKey: string, client?: SupabaseClient) {
    this.client =
      client ??
      createClient(url, anonKey, {
        auth: {
          persistSession: false,
          autoRefreshToken: true,
          detectSessionInUrl: false,
          flowType: 'implicit',
        },
      });
  }

  async signIn(email: string, password: string): Promise<void> {
    const { error } = await this.client.auth.signInWithPassword({ email, password });

    if (error) {
      // Supabase provides a stable code (invalid_credentials, email_not_confirmed, …). The UI
      // displays the code, not the raw message.
      throw new AuthError(error.code ?? 'invalid_credentials', 'No se pudo iniciar sesión.');
    }
  }

  async signOut(): Promise<void> {
    await this.client.auth.signOut();
  }

  async getAccessToken(): Promise<string | null> {
    const { data, error } = await this.client.auth.getSession();

    return error ? null : (data.session?.access_token ?? null);
  }

  async completeAuthRedirect(url: string): Promise<void> {
    const parsed = new URL(url);

    // A link that failed at the provider says so in the fragment (and sometimes in the query, as
    // staging showed); report the provider's code so the screen can tell "expired" from "already used".
    const fragmentParams = new URLSearchParams(parsed.hash.replace(/^#/, ''));
    const providerError = fragmentParams.get('error_code') ?? parsed.searchParams.get('error_code');

    if (providerError) {
      throw new AuthError(providerError, 'El enlace no es válido o ha caducado.');
    }

    // The normal path: the implicit flow hands the tokens in the fragment, which any tab can adopt —
    // that is the whole reason this client uses it (see the class comment).
    const accessToken = fragmentParams.get('access_token');
    const refreshToken = fragmentParams.get('refresh_token');

    if (accessToken && refreshToken) {
      const { error } = await this.client.auth.setSession({
        access_token: accessToken,
        refresh_token: refreshToken,
      });

      if (error) {
        throw new AuthError(error.code ?? 'auth_link_invalid', 'El enlace no es válido o ha caducado.');
      }

      return;
    }

    // Fallback for a project configured for PKCE: exchange the code. It needs the verifier of the tab
    // that asked for the link, which is why this is not the primary path.
    const code = parsed.searchParams.get('code');

    if (code) {
      const { error } = await this.client.auth.exchangeCodeForSession(code);

      if (error) {
        throw new AuthError(error.code ?? 'auth_link_invalid', 'El enlace no es válido o ha caducado.');
      }

      return;
    }

    throw new AuthError('auth_link_invalid', 'El enlace no es válido o ha caducado.');
  }

  async setPassword(password: string): Promise<void> {
    const { error } = await this.client.auth.updateUser({ password });

    if (error) {
      throw new AuthError(error.code ?? 'password_not_set', 'No se pudo establecer la contraseña.');
    }
  }

  async requestPasswordReset(email: string, redirectTo: string): Promise<void> {
    const { error } = await this.client.auth.resetPasswordForEmail(email, { redirectTo });

    if (error) {
      // A rate limit or a provider outage is worth reporting; "unknown address" is not, because
      // Supabase does not tell us either and the screen must not become an account oracle.
      throw new AuthError(error.code ?? 'reset_not_sent', 'No se pudo enviar el enlace de recuperación.');
    }
  }
}

/**
 * Used when no Supabase project is configured (the state of this repository until T18).
 *
 * It fails closed: email/password sign-in is refused with `auth_not_configured`. The development
 * token path exists so the SPA can be exercised against a real API with a token minted elsewhere;
 * that token still has to pass the API's signature, issuer, audience and account checks.
 */
export class UnconfiguredAuthClient implements AuthClient {
  readonly isConfigured = false;
  private token: string | null = null;

  async signIn(): Promise<void> {
    throw new AuthError(
      'auth_not_configured',
      'La autenticación no está configurada. Defina VITE_SUPABASE_URL y VITE_SUPABASE_ANON_KEY.',
    );
  }

  async signInWithToken(token: string): Promise<void> {
    this.token = token.trim() === '' ? null : token.trim();

    if (this.token === null) {
      throw new AuthError('validation_failed', 'El token no puede estar vacío.');
    }
  }

  async signOut(): Promise<void> {
    this.token = null;
  }

  async getAccessToken(): Promise<string | null> {
    return this.token;
  }

  async completeAuthRedirect(_url: string): Promise<void> {
    throw new AuthError(
      'auth_not_configured',
      'La autenticación no está configurada, así que no hay enlace que completar.',
    );
  }

  async setPassword(_password: string): Promise<void> {
    throw new AuthError(
      'auth_not_configured',
      'La autenticación no está configurada, así que no se puede establecer una contraseña.',
    );
  }

  async requestPasswordReset(_email: string, _redirectTo: string): Promise<void> {
    throw new AuthError(
      'auth_not_configured',
      'La autenticación no está configurada, así que no se puede enviar ningún enlace.',
    );
  }
}

export function createAuthClient(env: ImportMetaEnv = import.meta.env): AuthClient {
  const url = env.VITE_SUPABASE_URL?.trim();
  const anonKey = env.VITE_SUPABASE_ANON_KEY?.trim();

  if (url && anonKey) {
    return new SupabaseAuthClient(url, anonKey);
  }

  return new UnconfiguredAuthClient();
}
