import { screen, waitFor, within } from '@testing-library/react';
import { describe, expect, it } from 'vitest';
import { renderApp } from '../../test/renderApp';
import { FakeApi, makeRole } from '../../test/fakes';
import { ApiError } from '../../lib/errors';

/**
 * Inviting a user from the administration screen (#146b).
 *
 * The dialog no longer asks for a subject, and the company is required: an account without one sees an
 * empty product, which is the defect this whole piece of work started from.
 */
function adminApi(): FakeApi {
  const api = new FakeApi();
  api.me = {
    ...api.me,
    companyId: 'company-1',
    capabilities: [...api.me.capabilities, 'user.manage'],
  };
  api.roles = [makeRole({ key: 'editor', name: 'Editor' })];

  return api;
}

describe('UsersPage invitation', () => {
  it('invites without asking for a subject and sends the caller company', async () => {
    const api = adminApi();
    const { user } = renderApp({ api, route: '/admin/users' });

    await user.click(await screen.findByRole('button', { name: 'Invitar usuario' }));

    expect(await screen.findByRole('dialog')).toBeInTheDocument();
    // The UUID field is gone: the API creates the identity.
    expect(screen.queryByLabelText(/Sujeto/i)).toBeNull();

    await user.type(screen.getByLabelText(/^Correo/), 'nueva@example.test');
    await user.type(screen.getByLabelText(/^Nombre/), 'Nueva Persona');
    await user.click(screen.getByRole('button', { name: 'Enviar invitación' }));

    await waitFor(() => expect(api.inviteCalls).toHaveLength(1));

    expect(api.inviteCalls[0]).toEqual({
      email: 'nueva@example.test',
      displayName: 'Nueva Persona',
      companyId: 'company-1',
      roleKeys: ['editor'],
    });

    expect(api.calls).not.toContain('createUser');
  });

  it('shows the API code when the invitation is refused', async () => {
    const api = adminApi();
    api.inviteError = new ApiError(409, 'conflict', 'That subject is already provisioned.');

    const { user } = renderApp({ api, route: '/admin/users' });

    await user.click(await screen.findByRole('button', { name: 'Invitar usuario' }));

    await user.type(screen.getByLabelText(/^Correo/), 'duplicada@example.test');
    await user.type(screen.getByLabelText(/^Nombre/), 'Duplicada');
    await user.click(screen.getByRole('button', { name: 'Enviar invitación' }));

    expect(await screen.findByText('conflict')).toBeInTheDocument();
    // The dialog stays open so the operator can correct the address.
    expect(screen.getByRole('dialog')).toBeInTheDocument();
  });

  it('offers a company selector only when the caller may see every company', async () => {
    const api = adminApi();
    api.me = {
      ...api.me,
      capabilities: [...api.me.capabilities, 'company.read_all'],
    };
    api.companies = [
      { id: 'company-1', name: 'Empresa Demo' },
      { id: 'company-2', name: 'Otra Empresa' },
    ];

    const { user } = renderApp({ api, route: '/admin/users' });

    await user.click(await screen.findByRole('button', { name: 'Invitar usuario' }));

    const dialog = await screen.findByRole('dialog');
    const company = await within(dialog).findByLabelText(/^Empresa/);
    expect(company).toBeInTheDocument();

    // The options only exist once the select is opened.
    await user.click(company);
    expect(await screen.findByRole('option', { name: 'Otra Empresa' })).toBeInTheDocument();
  });

  it('keeps the company fixed when the caller administers only their own', async () => {
    const api = adminApi();
    const { user } = renderApp({ api, route: '/admin/users' });

    await user.click(await screen.findByRole('button', { name: 'Invitar usuario' }));

    const dialog = await screen.findByRole('dialog');
    const company = await within(dialog).findByLabelText(/^Empresa/);
    expect(company).toBeDisabled();
    expect(company).toHaveValue('company-1');
    expect(api.calls).not.toContain('listCompanies');
  });
});
