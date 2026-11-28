import { screen, waitFor } from '@testing-library/react';
import { afterEach, describe, expect, it } from 'vitest';
import { renderApp } from '../../test/renderApp';
import { FakeAuth } from '../../test/fakes';
import { AuthError } from '../../lib/errors';

/**
 * The password screen (#146b).
 *
 * It is reachable without a session — an invited person has none yet — it consumes the link
 * explicitly, and it always ends by closing the temporary session.
 */
describe('SetPasswordPage', () => {
  afterEach(() => {
    window.history.replaceState({}, '', '/');
  });

  it('consumes the link, sets the password and closes the temporary session', async () => {
    window.history.pushState({}, '', '/auth/set-password?code=abc123');

    const auth = new FakeAuth({ token: null });
    const { user } = renderApp({ auth, route: '/auth/set-password' });

    expect(await screen.findByRole('heading', { name: 'Establece tu contraseña' })).toBeInTheDocument();
    expect(auth.redirectCalls).toHaveLength(1);
    expect(auth.redirectCalls[0]).toContain('code=abc123');

    // The token is removed from the address bar once exchanged, so a reload cannot replay it.
    expect(window.location.search).toBe('');

    await user.type(screen.getByLabelText(/^Contraseña/), 'una-contraseña-larga');
    await user.type(screen.getByLabelText(/^Repite la contraseña/), 'una-contraseña-larga');
    await user.click(screen.getByRole('button', { name: 'Establecer contraseña' }));

    await waitFor(() => expect(auth.setPasswordCalls).toEqual(['una-contraseña-larga']));
    expect(auth.signOutCalls).toBe(1);

    // Lands on the login screen with the confirmation.
    expect(await screen.findByRole('heading', { name: 'Iniciar sesión' })).toBeInTheDocument();
    expect(await screen.findByText(/contraseña que elegiste/i)).toBeInTheDocument();
  });

  it('refuses a password shorter than twelve characters and never calls the provider', async () => {
    window.history.pushState({}, '', '/auth/set-password?code=abc123');

    const auth = new FakeAuth({ token: null });
    const { user } = renderApp({ auth, route: '/auth/set-password' });

    await screen.findByRole('heading', { name: 'Establece tu contraseña' });

    await user.type(screen.getByLabelText(/^Contraseña/), 'corta');
    await user.type(screen.getByLabelText(/^Repite la contraseña/), 'corta');
    await user.click(screen.getByRole('button', { name: 'Establecer contraseña' }));

    expect(await screen.findByText(/debe tener al menos 12 caracteres/)).toBeInTheDocument();
    expect(auth.setPasswordCalls).toEqual([]);
    expect(auth.signOutCalls).toBe(0);
  });

  it('refuses two different passwords', async () => {
    window.history.pushState({}, '', '/auth/set-password?code=abc123');

    const auth = new FakeAuth({ token: null });
    const { user } = renderApp({ auth, route: '/auth/set-password' });

    await screen.findByRole('heading', { name: 'Establece tu contraseña' });

    await user.type(screen.getByLabelText(/^Contraseña/), 'una-contraseña-larga');
    await user.type(screen.getByLabelText(/^Repite la contraseña/), 'otra-contraseña-larga');
    await user.click(screen.getByRole('button', { name: 'Establecer contraseña' }));

    expect(await screen.findByText(/no coinciden/)).toBeInTheDocument();
    expect(auth.setPasswordCalls).toEqual([]);
  });

  it('explains an expired or unusable link and offers the way out', async () => {
    const auth = new FakeAuth({ token: null });
    auth.redirectError = new AuthError('otp_expired');

    renderApp({ auth, route: '/auth/set-password' });

    expect(await screen.findByRole('heading', { name: 'Enlace no válido' })).toBeInTheDocument();
    expect(screen.getByText('otp_expired')).toBeInTheDocument();
    expect(screen.getByText(/ha caducado. Puedes solicitar uno nuevo/)).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Ir a iniciar sesión' })).toBeInTheDocument();
  });

  it('shows the provider code when the password is refused', async () => {
    window.history.pushState({}, '', '/auth/set-password?code=abc123');

    const auth = new FakeAuth({ token: null });
    auth.setPasswordError = new AuthError('weak_password');

    const { user } = renderApp({ auth, route: '/auth/set-password' });

    await screen.findByRole('heading', { name: 'Establece tu contraseña' });

    await user.type(screen.getByLabelText(/^Contraseña/), 'una-contraseña-larga');
    await user.type(screen.getByLabelText(/^Repite la contraseña/), 'una-contraseña-larga');
    await user.click(screen.getByRole('button', { name: 'Establecer contraseña' }));

    expect(await screen.findByText('weak_password')).toBeInTheDocument();
    // A failed attempt must not pretend the session was closed.
    expect(auth.signOutCalls).toBe(0);
  });
});
