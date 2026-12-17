// The API is addressed through its mount point. IIS strips "/api" as the PathBase of a child
// application, and the Vite proxy strips it in development.
export const apiBase = "/api";

/**
 * Where the browser goes to sign in, with the company chosen when one is known. A page it
 * visits, not a request this app makes.
 */
export function signInUrl(company?: string): string {
  const base = `${apiBase}/auth/sign-in`;
  return company ? `${base}?company=${encodeURIComponent(company)}` : base;
}

interface Problem {
  title?: string;
  detail?: string;
}

export class ApiError extends Error {
  status: number;
  problem?: Problem;

  constructor(status: number, message: string, problem?: Problem) {
    super(message);
    this.status = status;
    this.problem = problem;
  }
}

/** Whether a failed call was the server saying it has no such record. */
export function isNotFound(err: unknown): boolean {
  return err instanceof ApiError && err.status === 404;
}

/**
 * The reason to show a person for a failed call. The status text names the failure without
 * explaining it; the problem body's detail does.
 */
export function problemMessage(err: unknown): string {
  if (err instanceof ApiError) return err.problem?.detail ?? err.problem?.title ?? err.message;
  return err instanceof Error ? err.message : "Something went wrong.";
}

/** A path with its query string. Blank values are left out. */
export function withQuery(
  path: string,
  query: Record<string, string | number | null | undefined>,
): string {
  const params = new URLSearchParams();
  for (const [key, value] of Object.entries(query)) {
    if (value !== null && value !== undefined && String(value).trim() !== "")
      params.set(key, String(value).trim());
  }
  const text = params.toString();
  return text ? `${path}?${text}` : path;
}

/** A change with no body: the path says what to do and to what. */
export function post<T>(path: string): Promise<T> {
  return api<T>(path, { method: "POST" });
}

export async function api<T>(path: string, init: RequestInit = {}): Promise<T> {
  const headers = new Headers(init.headers);
  if (!headers.has("Accept")) headers.set("Accept", "application/json");

  // The API makes no change as an operator without this header. Another site cannot add it
  // to a request it starts in this browser, so an operator's session cannot be borrowed.
  if ((init.method ?? "GET").toUpperCase() !== "GET") headers.set("X-Clip-Request", "1");

  const res = await fetch(apiBase + path, { ...init, credentials: "same-origin", headers });

  if (res.status === 204) return undefined as T;

  const contentType = res.headers.get("content-type") ?? "";

  if (!res.ok) {
    let problem: Problem | undefined;
    if (contentType.includes("json")) {
      try {
        problem = (await res.json()) as Problem;
      } catch {
        /* a body that is not JSON after all explains nothing */
      }
    }
    throw new ApiError(res.status, res.statusText || `HTTP ${res.status}`, problem);
  }

  return (await res.json()) as T;
}
