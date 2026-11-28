import { useState, type FormEvent } from 'react';
import Alert from '@mui/material/Alert';
import AlertTitle from '@mui/material/AlertTitle';
import Box from '@mui/material/Box';
import Button from '@mui/material/Button';
import CircularProgress from '@mui/material/CircularProgress';
import Container from '@mui/material/Container';
import Dialog from '@mui/material/Dialog';
import DialogActions from '@mui/material/DialogActions';
import DialogContent from '@mui/material/DialogContent';
import DialogTitle from '@mui/material/DialogTitle';
import Paper from '@mui/material/Paper';
import Stack from '@mui/material/Stack';
import TextField from '@mui/material/TextField';
import Typography from '@mui/material/Typography';
import { Navigate, useLocation } from 'react-router-dom';
import { useServices } from '../../services';
import type { UiError } from '../../lib/errors';
import { describeError } from '../../lib/errors';
import { ErrorNotice } from '../../components/ErrorNotice';
import { LoadingScreen } from '../../components/LoadingScreen';
import { useSession } from './SessionProvider';
import { UnauthorizedPage } from './UnauthorizedPage';

/**
 * Sign-in.
 *
 * When Supabase is configured, the email/password form delegates to Supabase Auth. When it is not
 * (the repository's state until T18), the page says so with the code `auth_not_configured` instead
 * of pretending to authenticate. In development only, a token minted elsewhere can be pasted; it is
 * kept in memory and still validated by the API.
 *
 * Errors are displayed by code, never as a raw provider message.
 */
export function LoginPage() {
  const { status, error, signIn, signInWithToken } = useSession();
  const { auth } = useServices();
  const location = useLocation();
  const [email, setEmail] = useState('');
  const [password, setPassword] = useState('');
  const [submitting, setSubmitting] = useState(false);
  const [localError, setLocalError] = useState<UiError | null>(null);
  const [devToken, setDevToken] = useState('');
  const [tokenSubmitting, setTokenSubmitting] = useState(false);
  const [resetOpen, setResetOpen] = useState(false);
  const [resetEmail, setResetEmail] = useState('');
  const [resetSubmitting, setResetSubmitting] = useState(false);
  const [resetError, setResetError] = useState<UiError | null>(null);
  const [resetSent, setResetSent] = useState(false);

  // Set by the password screen after a successful invitation or recovery (#146b).
  const passwordSet = (location.state as { passwordSet?: boolean } | null)?.passwordSet === true;

  if (status === 'loading') {
    return <LoadingScreen label="Cargando sesión…" />;
  }

  if (status === 'authenticated') {
    return <Navigate to="/documents" replace />;
  }

  if (status === 'unauthorized') {
    return <UnauthorizedPage />;
  }

  const visibleError = localError ?? error;

  const handleSubmit = async (event: FormEvent<HTMLFormElement>) => {
    event.preventDefault();

    if (email.trim() === '' || password === '') {
      setLocalError({
        code: 'validation_failed',
        detail: 'Correo y contraseña son obligatorios.',
      });
      return;
    }

    setLocalError(null);
    setSubmitting(true);

    try {
      await signIn(email.trim(), password);
    } finally {
      setSubmitting(false);
    }
  };

  const handleTokenSubmit = async (event: FormEvent<HTMLFormElement>) => {
    event.preventDefault();

    if (devToken.trim() === '') {
      setLocalError({ code: 'validation_failed', detail: 'El token no puede estar vacío.' });
      return;
    }

    setLocalError(null);
    setTokenSubmitting(true);

    try {
      await signInWithToken(devToken.trim());
    } finally {
      setTokenSubmitting(false);
    }
  };

  const handleResetSubmit = async (event: FormEvent<HTMLFormElement>) => {
    event.preventDefault();

    if (resetEmail.trim() === '') {
      setResetError({ code: 'validation_failed', detail: 'Indique su correo electrónico.' });
      return;
    }

    setResetError(null);
    setResetSubmitting(true);

    try {
      await auth.requestPasswordReset(
        resetEmail.trim(),
        `${window.location.origin}/auth/set-password`,
      );
      // Always the same answer, whether or not the address has an account: the screen must not
      // become a way to discover which addresses exist.
      setResetSent(true);
    } catch (failure) {
      setResetError(describeError(failure));
    } finally {
      setResetSubmitting(false);
    }
  };

  return (
    <Container maxWidth="sm" sx={{ py: { xs: 4, sm: 8 }, px: 2 }}>
      <Paper variant="outlined" sx={{ p: { xs: 2.5, sm: 4 } }}>
        <Typography variant="h4" component="h1" gutterBottom>
          Iniciar sesión
        </Typography>
        <Typography variant="body1" color="text.secondary" sx={{ mb: 3 }}>
          Acceda con su cuenta de Convenciones para gestionar contratos colectivos.
        </Typography>

        {passwordSet ? (
          <Alert severity="success" sx={{ mb: 3 }}>
            Contraseña establecida. Ya puedes entrar con tu correo y la contraseña que elegiste.
          </Alert>
        ) : null}

        {!auth.isConfigured ? (
          <Alert severity="warning" sx={{ mb: 3 }}>
            <AlertTitle>Autenticación no configurada</AlertTitle>
            Falta configurar el proyecto de Supabase. Defina <code>VITE_SUPABASE_URL</code> y{' '}
            <code>VITE_SUPABASE_ANON_KEY</code>.
            <Box component="span" sx={{ display: 'block', mt: 1 }}>
              Código: <strong>auth_not_configured</strong>
            </Box>
          </Alert>
        ) : (
          <>
          <Box component="form" noValidate onSubmit={handleSubmit} aria-label="Formulario de acceso">
            <Stack spacing={2}>
              <TextField
                label="Correo electrónico"
                type="email"
                value={email}
                onChange={(event) => setEmail(event.target.value)}
                autoComplete="username"
                autoFocus
                required
              />
              <TextField
                label="Contraseña"
                type="password"
                value={password}
                onChange={(event) => setPassword(event.target.value)}
                autoComplete="current-password"
                required
              />
              <Button
                type="submit"
                variant="contained"
                size="large"
                disabled={submitting}
                startIcon={submitting ? <CircularProgress size={18} color="inherit" /> : undefined}
              >
                Entrar
              </Button>
            </Stack>
          </Box>

          <Box sx={{ mt: 2, textAlign: 'center' }}>
            <Button
              size="small"
              onClick={() => {
                setResetEmail(email);
                setResetSent(false);
                setResetError(null);
                setResetOpen(true);
              }}
            >
              ¿Olvidaste tu contraseña?
            </Button>
          </Box>
          </>
        )}

        {import.meta.env.DEV ? (
          <Box component="form" onSubmit={handleTokenSubmit} sx={{ mt: 3 }} aria-label="Sesión de desarrollo">
            <Typography variant="subtitle2" component="h2" gutterBottom>
              Sesión de desarrollo
            </Typography>
            <Typography variant="body2" color="text.secondary" sx={{ mb: 1 }}>
              Solo disponible en desarrollo. Pegue un token ya emitido para probar contra el API; se
              mantiene en memoria y nunca se guarda en el navegador.
            </Typography>
            <Stack spacing={1.5}>
              <TextField
                label="Token de acceso (solo desarrollo)"
                value={devToken}
                onChange={(event) => setDevToken(event.target.value)}
                multiline
                minRows={2}
                autoComplete="off"
              />
              <Button type="submit" variant="outlined" disabled={tokenSubmitting}>
                Usar token
              </Button>
            </Stack>
          </Box>
        ) : null}

        {visibleError ? <ErrorNotice error={visibleError} title="No se pudo iniciar sesión" /> : null}
      </Paper>

      <Dialog open={resetOpen} onClose={() => setResetOpen(false)} fullWidth maxWidth="xs" aria-labelledby="reset-password">
        <DialogTitle id="reset-password">Recuperar contraseña</DialogTitle>
        <DialogContent>
          {resetSent ? (
            <Stack spacing={2} sx={{ pt: 1 }}>
              <Typography variant="body2">
                Si existe una cuenta con ese correo, recibirás un enlace para establecer una contraseña
                nueva. El enlace caduca y solo puede usarse una vez.
              </Typography>
              <Button onClick={() => setResetOpen(false)}>Cerrar</Button>
            </Stack>
          ) : (
            <Box component="form" onSubmit={(event) => void handleResetSubmit(event)} noValidate>
              <Stack spacing={2} sx={{ pt: 1 }}>
                <Typography variant="body2" color="text.secondary">
                  Indica el correo con el que te dieron de alta. Te enviaremos un enlace para elegir una
                  contraseña.
                </Typography>
                <TextField
                  label="Correo electrónico"
                  type="email"
                  value={resetEmail}
                  onChange={(event) => setResetEmail(event.target.value)}
                  autoComplete="username"
                  required
                  fullWidth
                />
                {resetError ? (
                  <ErrorNotice error={resetError} title="No se pudo enviar el enlace" />
                ) : null}
                <DialogActions sx={{ px: 0 }}>
                  <Button onClick={() => setResetOpen(false)} disabled={resetSubmitting}>
                    Cancelar
                  </Button>
                  <Button
                    type="submit"
                    variant="contained"
                    disabled={resetSubmitting}
                    startIcon={resetSubmitting ? <CircularProgress size={16} color="inherit" /> : undefined}
                  >
                    Enviar enlace
                  </Button>
                </DialogActions>
              </Stack>
            </Box>
          )}
        </DialogContent>
      </Dialog>
    </Container>
  );
}
