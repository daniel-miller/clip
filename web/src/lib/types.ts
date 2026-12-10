export type Role = "operator" | "manager" | "none";

export interface Session {
  email: string;
  /** The company signed in with. Empty for a workstation's own sign-in. */
  company: string;
  role: Role;
  /** The handles of the clients a manager sees. Empty for anyone else. */
  clients: string[];
  /** Whether the person sees every client and how the deployment is set up. */
  isOperator: boolean;
  environment: string;
}

/** A company a person can sign in with. */
export interface SignInCompany {
  handle: string;
  name: string;
}

export type DispatchState = "open" | "ready" | "held" | "completed" | "cancelled";

export const dispatchStates: DispatchState[] = ["open", "ready", "held", "completed", "cancelled"];

export type DeliveryStatus =
  "pending" | "sending" | "queued" | "delivered" | "failed" | "rejected" | "cancelled" | "shredded";

// In the order a delivery moves through them, which is the order counts are shown in.
export const deliveryStatuses: DeliveryStatus[] = [
  "pending",
  "sending",
  "queued",
  "delivered",
  "failed",
  "rejected",
  "cancelled",
  "shredded",
];

export interface Dispatch {
  dispatchId: string;
  clientHandle: string;
  clientName: string;
  label: string | null;
  subject: string | null;
  state: DispatchState;
  domain: string;
  fromName: string | null;
  fromAddress: string;
  replyTo: string | null;
  tag: string | null;
  sendAt: string | null;
  deliveryCount: number;
  deliveries: Partial<Record<DeliveryStatus, number>>;
  createdAt: string;
  sealedAt: string | null;
  completedAt: string | null;
  heldAt: string | null;
  heldBy: string | null;
  cancelledAt: string | null;
  cancelledBy: string | null;
  sweptAt: string | null;
}

export interface DispatchPage {
  items: Dispatch[];
  /** How many dispatches match, across every page. */
  total: number;
  page: number;
  pageSize: number;
}

export interface Delivery {
  deliveryId: string;
  number: number;
  address: string;
  name: string | null;
  status: DeliveryStatus;
  attempts: number;
  courier: string | null;
  courierMessageId: string | null;
  /** The message reached a recipient off the allow-list, because its client's tag is always delivered. */
  pastAllowList: boolean;
  error: string | null;
  sentAt: string | null;
  settledAt: string | null;
  updatedAt: string;
}

export interface DeliveryPage {
  items: Delivery[];
  /** How many of the dispatch's deliveries match, across every page. */
  total: number;
  page: number;
  pageSize: number;
}

export interface RetryResult {
  /** How many deliveries went back in the queue. */
  retried: number;
  dispatch: Dispatch;
}

export interface CourierEvent {
  type: string;
  severity: string | null;
  recipient: string | null;
  reason: string | null;
  code: string | null;
  occurredAt: string;
  receivedAt: string;
}

export interface Message {
  deliveryId: string;
  dispatchId: string;
  status: DeliveryStatus;
  fromName: string | null;
  fromAddress: string;
  replyTo: string | null;
  toName: string | null;
  toAddress: string;
  cc: string[];
  bcc: string[];
  subject: string | null;
  html: string | null;
  text: string | null;
  sweptAt: string | null;
}

export interface Client {
  handle: string;
  name: string;
  isEnabled: boolean;
  domains: string[];
  activeKeys: number;
  lastUsedAt: string | null;
  dispatches: number;
}

/**
 * The home page. The window counts belong to the dispatches submitted in the last `days` days;
 * the rest are true now, however old the dispatch they belong to.
 */
export interface Dashboard {
  asOf: string;
  days: number;
  dispatches: number;
  /** One per recipient, in the window's dispatches. */
  messages: number;
  deliveries: Partial<Record<DeliveryStatus, number>>;
  held: number;
  open: number;
  /** Messages of sealed, unpaused dispatches not yet handed to the courier, scheduled ones too. */
  waiting: number;
  /** When the longest-waiting message that is already due became due. Null when none is. */
  oldestDueAt: string | null;
  lastSentAt: string | null;
  /** The clients that submitted mail in the window, most recent first. */
  clients: DashboardClient[];
}

export interface DashboardClient {
  handle: string;
  name: string;
  dispatches: number;
  messages: number;
  deliveries: Partial<Record<DeliveryStatus, number>>;
  lastSubmittedAt: string;
}

/** One of a client's keys. The secret is never sent after the key is issued. */
export interface ClientKey {
  prefix: string;
  label: string | null;
  createdAt: string;
  lastUsedAt: string | null;
  revokedAt: string | null;
}

/** A key just issued: the whole value, shown once. */
export interface IssuedKey {
  key: string;
  summary: ClientKey;
}

export interface Couriers {
  environment: string;
  active: string;
  mailgunDomains: string[];
  receivesEvents: boolean;
  allowedRecipients: string[];
  /** Clients' tags whose mail reaches its recipient past the allow-list, one message to a dispatch. */
  alwaysDeliver: { client: string; tag: string }[];
  workerEnabled: boolean;
  retainDays: number;
}

export interface ShreddedMessage {
  name: string;
  writtenAt: string;
  bytes: number;
  deliveryId: string | null;
  domain: string | null;
  from: string | null;
  to: string | null;
  cc: string[];
  bcc: string[];
  subject: string | null;
  tag: string | null;
}

export interface ShreddedList {
  isWriting: boolean;
  keep: number;
  items: ShreddedMessage[];
}

export interface ShreddedFile {
  name: string;
  html: string;
}

export interface About {
  build: {
    version: string;
    /** The commit the binary was built from. Null outside a git checkout. */
    commit: string | null;
  };
  server: {
    machineName: string;
    environment: string;
    framework: string;
    operatingSystem: string;
    architecture: string;
    processorCount: number;
    processId: number;
    processStartedAt: string;
    processUptime: string;
    workingSetBytes: number;
    gcTotalMemoryBytes: number;
    serverTime: string;
    timezone: string;
  };
  /** Every company people sign in with, and the operators listed under it. */
  companies: { handle: string; name: string; operators: string[] }[];
  session: {
    email: string;
    /** The company signed in with. Empty for a workstation's own sign-in. */
    company: string;
    role: Role;
    lifetimeHours: number;
    expiresAt: string | null;
  };
}
