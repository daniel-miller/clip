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

/** What a workstation's own sign-in is looking at Clip as. Local development only. */
export interface DevView {
  /** Every client's handle. */
  clients: string[];
  /** The clients it manages now. Empty when it is an operator. */
  managerOf: string[];
}

/** One configuration value. A secret's value is never sent: only whether it is set. */
export interface Setting {
  /** The full name, its sections joined by colons. */
  key: string;
  value: string | null;
  isSecret: boolean;
  isSet: boolean;
  /** A value an operator chose in the web app, in force in place of `value`. */
  override?: SettingOverride | null;
}

export interface SettingOverride {
  value: string;
  /** Who chose it, as operator/address. */
  changedBy: string;
  changedAt: string;
}

export interface Settings {
  environment: string;
  settings: Setting[];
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
  /**
   * Why the message was sent or shredded. Null where every message is sent, before it is handed
   * over, and for a delivery made before Clip recorded it.
   */
  reason: string | null;
  reasonDetail: string | null;
  /** The cc and bcc addresses left out of the message, because they are not on the allowed list. */
  removedCopies: string[];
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

/** The event types a courier reports. Any other name is still stored and listed. */
export const courierEventTypes = [
  "accepted",
  "delivered",
  "failed",
  "rejected",
  "opened",
  "clicked",
  "unsubscribed",
  "complained",
];

/** One event on the events page, with the mail it is about when Clip sent that mail. */
export interface ReportedEvent extends CourierEvent {
  eventId: string;
  courier: string;
  courierMessageId: string | null;
  /** The courier's identifier for the account the event came from. */
  account: string | null;
  /** What this deployment calls that account. Null when it has given it no name. */
  accountName: string | null;
  /** The sending domain the event is about. */
  domain: string | null;
  /** Which of the sender's queues the message came from. Null when the sender named none. */
  queue: string | null;
  /** The courier's name for the key or login the message was sent with. Never a secret. */
  credential: string | null;
  /** Null when the event matched no delivery. */
  deliveryId: string | null;
  dispatchId: string | null;
  /** The dispatch's label, or its subject when it has no label. */
  dispatchLabel: string | null;
  clientHandle: string | null;
  clientName: string | null;
  /** What the courier sent, as JSON text. Only on an event read on its own, and not once swept. */
  payload?: string;
}

/** One part of a queue's name, offered as a filter: what to call it and the values seen. */
export interface EventQueuePart {
  label: string;
  values: string[];
}

/** A courier account events came from, with the name this deployment gives it. */
export interface EventAccount {
  account: string;
  name: string | null;
}

export interface ReportedEventPage {
  items: ReportedEvent[];
  /** How many events match, across every page. */
  total: number;
  /** When Clip received the oldest event that matches. Null when none does. */
  oldestAt: string | null;
  page: number;
  pageSize: number;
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
  /** The domains among them whose mail not sent through Clip the client's managers see. */
  outsideMailDomains: string[];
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
  /** The courier in force, which an operator may have chosen in place of `configured`. */
  active: string;
  /** The courier configuration names. */
  configured: string;
  mailgunDomains: string[];
  receivesEvents: boolean;
  allowedRecipients: string[];
  /**
   * Clients' tags whose mail reaches its recipient past the allow-list, one message to a
   * dispatch: configuration's, as each client's managers changed them. Only those in force.
   */
  alwaysDeliver: AlwaysDeliverTag[];
  workerEnabled: boolean;
  retainDays: number;
}

/** Who mail handed to a deployment really reaches. */
export type MailReach = "nobody" | "allowed" | "everyone";

/** One client's tag that is always delivered, or was until someone took it away. */
export interface AlwaysDeliverTag {
  client: string;
  tag: string;
  /** Configuration names it, so it is one of the client's defaults. False when it was added here. */
  isConfigured: boolean;
  /** A default taken away in the web app. It does not apply. */
  isRemoved: boolean;
  /** Who added it or took it away, as operator/address. Null for a default as configured. */
  changedBy: string | null;
  changedAt: string | null;
}

/** A client's always-delivered tags, and whether they matter on this environment. */
export interface ClientAlwaysDeliver {
  /** The tags only change anything while this is "allowed". */
  mailReaches: MailReach;
  /** Every tag that applies, and each default taken away. */
  tags: AlwaysDeliverTag[];
}

/** Which courier carries the mail, and whether an operator chose it. */
export interface ActiveCourier {
  active: string;
  configured: string;
  /** Who chose `active`, as operator/address. Null when configuration's courier stands. */
  changedBy: string | null;
  changedAt: string | null;
  /** The couriers that may be chosen: those reaching no more people than configuration's, it first. */
  choices: string[];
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
  /**
   * Which of the sender's queues it came from, as an event shows it. Null when the sender
   * attached none, and on a message shredded before Clip kept the sender's variables.
   */
  queue: string | null;
  /** Why it was shredded. Null on a message shredded before Clip recorded it. */
  reason: string | null;
  reasonDetail: string | null;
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
