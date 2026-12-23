import { Link } from "react-router";
import { Card } from "@/components/ui/card";
import { cn } from "@/lib/cn";
import { plural } from "@/lib/status";
import type { Couriers, MailReach } from "@/lib/types";

/** A headline names this many allowed entries, and counts them past it. */
const NAMED_ENTRIES = 3;

function reachOf(c: Couriers): MailReach {
  if (c.active === "shredder") return "nobody";
  return c.allowedRecipients.length > 0 ? "allowed" : "everyone";
}

/** "a", "a and b", or "a, b and c". */
function joined(values: string[]): string {
  if (values.length < 2) return values.join("");
  return `${values.slice(0, -1).join(", ")} and ${values[values.length - 1]}`;
}

function reachText(c: Couriers, reach: MailReach): { headline: string; detail: string } {
  if (reach === "nobody")
    return {
      headline: "Mail reaches nobody",
      detail:
        "The Shredder courier accepts every message and sends none. Each is kept as a file to look at.",
    };

  if (reach === "everyone")
    return {
      headline: "Mail reaches everyone it is addressed to",
      detail: "No allow-list is set in this environment.",
    };

  const allowed = c.allowedRecipients;
  // A default an operator took away no longer applies.
  const tags = c.alwaysDeliver.filter((rule) => !rule.isRemoved).length;
  return {
    headline:
      allowed.length > NAMED_ENTRIES
        ? `Mail reaches only ${allowed.length} addresses and domains`
        : `Mail reaches only ${joined(allowed)}`,
    detail:
      tags > 0
        ? `Everything else is shredded, except ${plural(tags, "always-delivered tag", "always-delivered tags")}.`
        : "Everything else is shredded.",
  };
}

const REACH_LOOK: Record<MailReach, { icon: string; iconTone: string; card: string }> = {
  allowed: {
    icon: "fa-filter",
    iconTone: "text-primary",
    card: "border-primary/25 bg-primary/5",
  },
  nobody: { icon: "fa-ban", iconTone: "text-muted-foreground", card: "bg-muted" },
  everyone: { icon: "fa-globe", iconTone: "text-muted-foreground", card: "" },
};

/**
 * Who mail really reaches, said first. Every answer is a valid configuration, so none of them is
 * coloured as a warning. The dashboard shows it too outside live, where little mail arriving is
 * usually the environment doing its job.
 */
export function MailReachStrip({ couriers }: { couriers: Couriers }) {
  const reach = reachOf(couriers);
  const { headline, detail } = reachText(couriers, reach);
  const look = REACH_LOOK[reach];

  return (
    <Card
      role="region"
      aria-label="Who mail reaches"
      className={cn("flex flex-wrap items-start gap-x-3 gap-y-1 px-4 py-3.5", look.card)}
    >
      <i
        className={cn("fa-sharp fa-regular fa-fw mt-1 text-base", look.icon, look.iconTone)}
        aria-hidden="true"
      />
      {/* The basis is what makes the link drop to its own line on a phone, not squeeze the text. */}
      <div className="min-w-0 flex-1 basis-60">
        <p className="text-foreground-strong text-base leading-6 font-semibold [overflow-wrap:anywhere]">
          {headline}
        </p>
        <p className="text-muted-foreground mt-0.5 text-sm">{detail}</p>
      </div>
      {reach !== "everyone" && (
        <Link
          to="/shredded"
          className="text-link shrink-0 text-sm leading-6 font-medium hover:underline max-sm:pl-8"
        >
          See shredded mail
        </Link>
      )}
    </Card>
  );
}
