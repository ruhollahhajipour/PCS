/**
 * Resolves the API base URL for the current build.
 *
 * - Development: VITE_API_URL if set, otherwise the same-origin "/api" proxy.
 * - Production without configuration: use same-origin "/api" so the UI can
 *   render in a frontend-only preview. Login must remain disabled until a real
 *   backend URL is configured.
 * - Production with configuration:
 *   - "/api": same-origin API used by the Windows on-premise installer.
 *   - absolute HTTPS URL ending in "/api": API URL used by cloud deployments.
 */
export function resolveApiBaseUrl(
  configured: string | undefined,
  isProduction: boolean
): string {
  const value = configured?.trim();

  if (!value) {
    return "/api";
  }

  if (!isProduction) {
    return value;
  }

  // Same-origin path (on-premise). Protocol-relative "//host/api" is rejected.
  if (value.startsWith("/") && !value.startsWith("//")) {
    if (value.replace(/\\/+$/, "") !== "/api") {
      throw new Error(
        "A same-origin VITE_API_URL must be exactly /api."
      );
    }

    return "/api";
  }

  let parsed: URL;

  try {
    parsed = new URL(value);
  }
  catch {
    throw new Error(
      "VITE_API_URL must be /api or an absolute HTTPS URL ending in /api."
    );
  }

  if (
    parsed.protocol !== "https:" ||
    parsed.pathname.replace(/\\/+$/, "") !== "/api" ||
    parsed.search ||
    parsed.hash
  ) {
    throw new Error(
      "VITE_API_URL must use HTTPS and point exactly to the API base path ending in /api."
    );
  }

  return value;
}
