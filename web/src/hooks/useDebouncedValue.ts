import { useEffect, useState } from "react";

/**
 * A value that settles before it is used. The delay is the caller's, because a text box typed
 * into wants 300ms and a control clicked once wants none at all.
 */
export function useDebouncedValue<T>(value: T, delayMs: number): T {
  const [settled, setSettled] = useState(value);

  useEffect(() => {
    const timer = setTimeout(() => setSettled(value), delayMs);
    return () => clearTimeout(timer);
  }, [value, delayMs]);

  return settled;
}
