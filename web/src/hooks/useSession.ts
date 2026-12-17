import { useQuery } from "@tanstack/react-query";
import { api, ApiError } from "@/lib/api";
import type { Session } from "@/lib/types";

/**
 * Who is signed in. Null when nobody is, which the API says with a 401 and this turns into an
 * answer, because "signed out" is a state the app shows and not a failure.
 */
export function useSession() {
  return useQuery({
    queryKey: ["session"],
    queryFn: async (): Promise<Session | null> => {
      try {
        return await api<Session>("/auth/session");
      } catch (err) {
        if (err instanceof ApiError && err.status === 401) return null;
        throw err;
      }
    },
    staleTime: 60_000,
  });
}
