import { isAxiosError } from "axios";

import {
  Alert,
  Box,
  Button,
  Checkbox,
  Link,
  FormControlLabel,
  Paper,
  Stack,
  TextField,
  Typography,
} from "@mui/material";

import LockOutlinedIcon from "@mui/icons-material/LockOutlined";
import { useState, type FormEvent } from "react";
import { Link as RouterLink, useNavigate } from "react-router-dom";

import { useAuth } from "../context/useAuth";

export default function Login() {
  const navigate = useNavigate();
  const { login } = useAuth();
  const backendConfigured = Boolean(import.meta.env.VITE_API_URL?.trim());

  const [username, setUsername] = useState("");
  const [password, setPassword] = useState("");

  const [rememberMe, setRememberMe] = useState(false);
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState("");

  async function handleSubmit(
    event: FormEvent<HTMLFormElement>
  ) {
    event.preventDefault();

    if (!backendConfigured) {
      return;
    }

    setError("");

    if (!username.trim() || !password) {
      setError(
        "Please enter your username or email and password."
      );
      return;
    }

    try {
      setLoading(true);

      await login({
        username: username.trim(),
        password,
      });

      navigate("/dashboard", {
        replace: true,
      });
    } catch (err: unknown) {
      console.error("LOGIN ERROR", err);

      const message =
        isAxiosError<{ message?: unknown }>(err) &&
        typeof err.response?.data?.message === "string"
          ? err.response.data.message
          : "Invalid username or password.";

      setError(message);
    } finally {
      setLoading(false);
    }
  }

  return (
    <Box
      sx={{
        width: "100vw",
        minHeight: "100vh",

        backgroundImage: `
          linear-gradient(
            rgba(10,20,35,.70),
            rgba(10,20,35,.80)
          ),
          url('/images/login-bg.jpg')
        `,

        backgroundSize: "cover",
        backgroundPosition: "center",
        backgroundRepeat: "no-repeat",

        display: "flex",
        justifyContent: "center",
        alignItems: "center",
        boxSizing: "border-box",
        py: 3,
      }}
    >
      <Paper
        elevation={12}
        sx={{
          width: 480,
          maxWidth: "calc(100vw - 40px)",

          borderRadius: 7,
          p: 5,

          background: "rgba(255,255,255,.88)",
          backdropFilter: "blur(20px)",

          border:
            "1px solid rgba(255,255,255,.35)",

          boxShadow:
            "0 30px 80px rgba(0,0,0,.35)",
        }}
      >
        <form onSubmit={handleSubmit}>
          <Stack spacing={3}>
            <Box textAlign="center">
              <LockOutlinedIcon
                color="primary"
                sx={{
                  fontSize: 58,
                  mb: 2,
                }}
              />

              <Typography
                variant="h4"
                fontWeight={800}
              >
                PCS
              </Typography>

              <Typography color="text.secondary">
                Project Control Suite
              </Typography>

              <Typography
                fontSize={13}
                mt={1}
                color="#64748B"
              >
                Powered by KNG Engineering
              </Typography>
            </Box>

            {!backendConfigured && (
              <Alert severity="warning">
                Preview mode: the API backend is not connected.
                This sign-in screen is available for visual review,
                but authentication and live project data are unavailable.
              </Alert>
            )}

            {error && (
              <Alert
                severity="error"
                onClose={() => setError("")}
              >
                {error}
              </Alert>
            )}

            <TextField
              fullWidth
              label="Username or email"
              value={username}
              onChange={(event) =>
                setUsername(event.target.value)
              }
              autoComplete="username"
              autoFocus
              disabled={loading || !backendConfigured}
            />

            <TextField
              fullWidth
              label="Password"
              type="password"
              value={password}
              onChange={(event) =>
                setPassword(event.target.value)
              }
              autoComplete="current-password"
              disabled={loading || !backendConfigured}
            />

            <FormControlLabel
              control={
                <Checkbox
                  checked={rememberMe}
                  onChange={(event) =>
                    setRememberMe(event.target.checked)
                  }
                  disabled={loading || !backendConfigured}
                />
              }
              label="Remember Me"
            />

            {backendConfigured && (
              <Box textAlign="right">
                <Link
                  component={RouterLink}
                  to="/forgot-password"
                  underline="hover"
                  fontSize={14}
                >
                  Forgot password?
                </Link>
              </Box>
            )}

            <Button
              fullWidth
              size="large"
              variant="contained"
              type="submit"
              disabled={loading || !backendConfigured}
              sx={{
                py: 1.5,
                borderRadius: 3,
                fontWeight: 700,
              }}
            >
              {loading ? "Signing In..." : "Sign In"}
            </Button>
          </Stack>
        </form>
      </Paper>
    </Box>
  );
}
