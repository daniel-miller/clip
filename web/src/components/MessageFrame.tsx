import { cn } from "@/lib/cn";

/**
 * An email body, shown as its recipient would see it.
 *
 * The html is what a client submitted, so it is never put into this page as markup. It goes
 * into a frame with an empty sandbox: no script runs, no form submits, nothing in it can reach
 * this app or its session. Links are made to open in a new tab, because a sandboxed frame
 * cannot navigate the page it sits in.
 */
export function MessageFrame({
  html,
  title,
  className,
}: {
  html: string;
  title: string;
  className?: string;
}) {
  const document = `<base target="_blank">${html}`;

  return (
    <iframe
      title={title}
      sandbox="allow-popups allow-popups-to-escape-sandbox"
      referrerPolicy="no-referrer"
      srcDoc={document}
      className={cn("border-border h-[28rem] w-full rounded-lg border bg-white", className)}
    />
  );
}
