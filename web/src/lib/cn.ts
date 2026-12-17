import { clsx, type ClassValue } from "clsx";
import { extendTailwindMerge } from "tailwind-merge";

/**
 * tailwind-merge only knows Tailwind's own font sizes. Without this it reads Loom's two extra steps
 * (tokens/base.css) as text colours, so `cn("text-sm-minus", "text-warning")` would drop the size
 * and keep the colour.
 */
const twMerge = extendTailwindMerge({
  extend: { theme: { text: ["sm-minus", "display"] } },
});

export function cn(...inputs: ClassValue[]) {
  return twMerge(clsx(inputs));
}
