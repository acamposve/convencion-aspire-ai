import { useCallback, useEffect, useState, type FormEvent } from 'react';
import Alert from '@mui/material/Alert';
import Box from '@mui/material/Box';
import Button from '@mui/material/Button';
import CircularProgress from '@mui/material/CircularProgress';
import Container from '@mui/material/Container';
import Paper from '@mui/material/Paper';
import Stack from '@mui/material/Stack';
import TextField from '@mui/material/TextField';
import Typography from '@mui/material/Typography';
import { useNavigate } from 'react-router-dom';
import { useServices } from '../../services';
import { describeError, type UiError } from '../../lib/errors';
import { ErrorNotice } from '../../components/ErrorNotice';
import { LoadingScreen } from '../../components/LoadingScreen';
import { useSession } from './SessionProvider';

/** The minimum the runbook asks for: twelve characters and no composition rules (NIST SP 800-63B). */
const MINIMUM_PASSWORD_LENGTH = 12;

type Stage = 'preparing' | 'ready' | 'invalid';

/**
 * The one password screen, shared by an invitation and a recovery link (#146b, ADR-030).
 *
 * The link is consumed explicitly: the client is configured with `detectSessionInUrl: false`, so
 * nothing is picked up behind the scenes, and the URL is cleaned once the token has been exchanged so
 * a reload cannot replay it.
 *
 * After the password is set the temporary session is closed and the person lands on the login screen
 * with a confirmation. No session, no token and no password survive this screen.
 */
export function SetPasswordPage() {
  const { auth } = useServices();
  const { signOut } = useSession();
  const navigate = useNavigate();
  const [stage, setStage] = useState<Stage>('preparing');
  const [password, setPassword] = useState('');
  const [confirmation, setConfirmation] = useState('');
  const [error, setError] = useState<UiError | null>(null);
  const [submitting, setSubmitting] = useState(false);

  useEffect(() => {
    let cancelled = false;

    void (async () => {
      try {
        await auth.completeAuthRedirect(window.location.href);

        if (cancelled) {
          return;
        }

        // The token has been exchanged: remove it from the address bar so a reload cannot reuse it.
        window.history.replaceState({}, document.title, window.location.pathname);
        setStage('ready');
      } catch (failure) {
        if (!cancelled) {
          setError(describeError(failure));
          setStage('invalid');
        }
      }
    })();

    return () => {
      cancelled = true;
    };
  }, [auth]);

  const submit = useCallback(
    async (event: FormEvent<HTMLFormElement>) => {
      event.preventDefault();

      if (password.length < MINIMUM_PASSWORD_LENGTH) {
        setError({
          code: 'validation_failed',
          detail: `La contraseña debe tener al menos ${MINIMUM_PASSWORD_LENGTH} caracteres.`,
        });
        return;
      }

      if (password !== confirmation) {
        setError({ code: 'validation_failed', detail: 'Las dos contraseñas no coinciden.' });
        return;
      }

      setError(null);
      setSubmitting(true);

      try {
        await auth.setPassword(password);
        // The session the link created exists only to set the password. Signing out through the
        // provider — not the auth client directly — also clears the in-memory session state; without
        // that, the login screen would still believe there is a session and bounce to /documents.
        await signOut();
        navigate('/login', { replace: true, state: { passwordSet: true } });
      } catch (failure) {
        setError(describeError(failure));
      } finally {
        setSubmitting(false);
      }
    },
    [auth, confirmation, navigate, password, signOut],
  );

  if (stage === 'preparing') {
    return <LoadingScreen label="Comprobando el enlace…" />;
  }

  return (
    <Container maxWidth="sm" sx={{ py: { xs: 4, sm: 8 } }}>
      <Paper sx={{ p: { xs: 3, sm: 4 } }} elevation={0} variant="outlined">
        <Typography variant="h5" component="h1" sx={{ fontWeight: 700, mb: 1 }}>
          {stage === 'invalid' ? 'Enlace no válido' : 'Establece tu contraseña'}
        </Typography>

        {stage === 'invalid' ? (
          <Stack spacing={2}>
            <Typography variant="body2" color="text.secondary">
              El enlace de invitación o recuperación no es válido o ha caducado. Solicita uno nuevo
              desde la pantalla de acceso.
            </Typography>

            {error ? <ErrorNotice error={error} title="No se pudo usar el enlace" /> : null}

            <Button variant="contained" onClick={() => navigate('/login', { replace: true })}>
              Ir a iniciar sesión
            </Button>
          </Stack>
        ) : (
          <Box component="form" onSubmit={(event) => void submit(event)} noValidate>
            <Stack spacing={2}>
              <Typography variant="body2" color="text.secondary">
                Elige una contraseña de al menos {MINIMUM_PASSWORD_LENGTH} caracteres. Después entrarás
                con tu correo y esa contraseña.
              </Typography>

              <TextField
                label="Contraseña"
                type="password"
                value={password}
                onChange={(event) => setPassword(event.target.value)}
                autoComplete="new-password"
                required
                fullWidth
                helperText={`Mínimo ${MINIMUM_PASSWORD_LENGTH} caracteres.`}
              />

              <TextField
                label="Repite la contraseña"
                type="password"
                value={confirmation}
                onChange={(event) => setConfirmation(event.target.value)}
                autoComplete="new-password"
                required
                fullWidth
              />

              {error ? <ErrorNotice error={error} title="No se pudo establecer la contraseña" /> : null}

              <Button
                type="submit"
                variant="contained"
                disabled={submitting}
                startIcon={submitting ? <CircularProgress size={16} color="inherit" /> : undefined}
              >
                Establecer contraseña
              </Button>

              <Alert severity="info" variant="outlined">
                Al terminar se cerrará esta sesión temporal y volverás a la pantalla de acceso.
              </Alert>
            </Stack>
          </Box>
        )}
      </Paper>
    </Container>
  );
}
