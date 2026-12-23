import { ReasonLine } from "@/components/ReasonLine";
import { Badge, type BadgeProps } from "@/components/ui/badge";
import { Tooltip, TooltipContent, TooltipTrigger } from "@/components/ui/tooltip";
import { NOT_RECORDED, shreddedLabel } from "@/lib/reasons";

type Look = Pick<BadgeProps, "variant" | "className">;

const LOOKS: Record<string, Look> = {
  shredder: { variant: "secondary" },
  "not-allowed": { variant: "outline" },
  "not-alone": { variant: "warning" },
  "shredder-test": { variant: "default", className: "bg-primary/10 text-primary" },
  [NOT_RECORDED]: {
    variant: "outline",
    className: "border-muted-foreground/50 text-muted-foreground border-dashed",
  },
};

/** Why a message was shredded: a short badge, with the whole reason in its tooltip. */
export function ShreddedReason({ code, detail }: { code: string | null; detail: string | null }) {
  const look = LOOKS[code ?? NOT_RECORDED] ?? { variant: "outline" };

  return (
    <Tooltip>
      <TooltipTrigger className="rounded-badge focus-visible:ring-primary cursor-default text-left focus-visible:ring-2 focus-visible:outline-none">
        <Badge {...look}>{shreddedLabel(code)}</Badge>
      </TooltipTrigger>
      <TooltipContent className="max-w-sm">
        {code === null ? (
          "Shredded before Clip recorded a reason"
        ) : (
          <ReasonLine reason={{ code, detail }} />
        )}
      </TooltipContent>
    </Tooltip>
  );
}
