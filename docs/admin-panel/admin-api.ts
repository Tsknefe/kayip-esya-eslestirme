/**
 * Kayip Esya - Admin Panel API Contract (Phase 28.5).
 *
 * Import into the web frontend. The browser MUST receive a token from the
 * normal login flow; never embed a signing key or privileged GUID here.
 * Display capabilities are UI hints; server-side authorization is mandatory.
 *
 * Requires CORS:AllowedOrigins to explicitly include the frontend's origin
 * when the UI and API are on different browser origins.
 */

export type UUID = string;
export type IsoUtc = string;
export type UserRole = "User" | "Staff" | "Moderator" | "Administrator";
export type ReportStatus = "Active" | "Resolved" | "Cancelled";
export type ReportType = "Lost" | "Found";
export type OwnershipClaimStatus =
  | "Pending" | "Approved" | "Rejected" | "Cancelled" | "Delivered";
export type ModerationStatus = "Pending" | "Dismissed" | "Escalated";
export type ModerationTargetType = "Report" | "OwnershipClaim";
export type ModerationReason =
  | "IncorrectInformation" | "InappropriateContent" | "SuspectedFraud" | "Other";

export interface AdminCapabilities {
  canViewDashboard: boolean;
  canViewReports: boolean;
  canViewClaims: boolean;
  canViewUsers: boolean;
  canReviewModeration: boolean;
  canHideReports: boolean;
  canRestoreReports: boolean;
  canViewAudit: boolean;
  canManageRoles: boolean;
}

export interface AdminSession {
  id: UUID;
  displayName: string;
  /** Actual DB role. Bootstrap access does not silently change this. */
  role: UserRole;
  bootstrapAdministrator: boolean;
  capabilities: AdminCapabilities;
}

export interface AdminSummary {
  users: number;
  activeLost: number;
  activeFound: number;
  resolvedReports: number;
  hiddenReports: number;
  pendingClaims: number;
  approvedClaims: number;
  deliveredClaims: number;
}

export interface AdminUser {
  id: UUID;
  displayName: string;
  role: UserRole;
  createdAtUtc: IsoUtc;
}

export interface AdminReport {
  id: UUID;
  ownerId: UUID;
  reportType: ReportType;
  status: ReportStatus;
  category: string;
  title: string;
  locationText: string;
  isHidden: boolean;
  createdAtUtc: IsoUtc;
}

export interface AdminClaim {
  id: UUID;
  lostReportId: UUID;
  foundReportId: UUID;
  requesterId: UUID;
  status: OwnershipClaimStatus;
  createdAtUtc: IsoUtc;
  reviewedAtUtc: IsoUtc | null;
  deliveredAtUtc: IsoUtc | null;
}

export interface ModerationQueueItem {
  id: UUID;
  reporterId: UUID;
  targetType: ModerationTargetType;
  targetId: UUID;
  reason: ModerationReason;
  status: ModerationStatus;
  createdAtUtc: IsoUtc;
  reviewedAtUtc: IsoUtc | null;
}

export interface ModerationDetail extends ModerationQueueItem {
  note: string;
  reviewerId: UUID | null;
  reviewNote: string | null;
}

export interface RoleAuditEntry {
  id: UUID;
  actorId: UUID;
  targetUserId: UUID;
  action: string;
  oldRole: UserRole;
  newRole: UserRole;
  occurredAtUtc: IsoUtc;
}

export interface VisibilityAuditEntry {
  id: UUID;
  reportId: UUID;
  actorId: UUID;
  moderationCaseId: UUID | null;
  wasHidden: boolean;
  isHidden: boolean;
  reason: string;
  occurredAtUtc: IsoUtc;
}

export interface PageOptions {
  offset?: number;
  limit?: number;
}

export interface ReportsFilter extends PageOptions {
  status?: ReportStatus;
  reportType?: ReportType;
  isHidden?: boolean;
}

export interface ClaimsFilter extends PageOptions {
  status?: OwnershipClaimStatus;
}

export interface ModerationFilter extends PageOptions {
  status?: ModerationStatus;
}

export interface ModerationDecision {
  status: "Dismissed" | "Escalated";
  note: string;
}

export interface VisibilityChange {
  hidden: boolean;
  /** Required when hidden=true; must refer to an Escalated case for this report. */
  moderationCaseId?: UUID;
  reason: string;
}

export interface RoleChangeResult {
  id: UUID;
  role: UserRole;
  changed: boolean;
}

export interface VisibilityChangeResult {
  reportId: UUID;
  isHidden: boolean;
}

export class AdminApiError extends Error {
  constructor(public readonly status: number, message: string) {
    super(message);
    this.name = "AdminApiError";
  }
}

type ParamValue = string | number | boolean | undefined | null;

function toQuery(input: Record<string, ParamValue>): string {
  const entries = Object.entries(input)
    .filter((pair): pair is [string, string | number | boolean] =>
      pair[1] !== undefined && pair[1] !== null)
    .map(([key, value]) => [key, String(value)] as const);
  const query = new URLSearchParams(entries);
  return query.toString() ? "?" + query.toString() : "";
}

/**
 * A tiny typed adapter, deliberately independent of React/Flutter/Next.js.
 * Access tokens must be supplied by an existing authenticated session.
 * Never put tokens in source control, URLs or localStorage.
 */
export function createAdminApi(
  apiBaseUrl: string,
  getAccessToken: () => string | null,
) {
  const base = apiBaseUrl.replace(/\/+$/, "");

  async function request<T>(
    method: "GET" | "PUT",
    path: string,
    body?: unknown,
    signal?: AbortSignal,
  ): Promise<T> {
    const token = getAccessToken();
    if (!token) throw new AdminApiError(401, "Authentication required.");

    const response = await fetch(base + "/api/v1/admin" + path, {
      method,
      headers: {
        Authorization: "Bearer " + token,
        ...(body === undefined ? {} : { "Content-Type": "application/json" }),
      },
      body: body === undefined ? undefined : JSON.stringify(body),
      signal,
      cache: "no-store",
      credentials: "omit",
    });
    if (!response.ok) {
      // 401: reauthenticate; 403: remove privileged UI. Do not retry mutations.
      throw new AdminApiError(response.status,
        response.status === 401 ? "Session expired or missing." :
        response.status === 403 ? "Permission denied." :
        response.status === 409 ? "Record changed. Reload before retrying." :
        "Request failed (" + response.status + ").");
    }
    return await response.json() as T;
  }

  return {
    me: (signal?: AbortSignal) =>
      request<AdminSession>("GET", "/me", undefined, signal),
    summary: (signal?: AbortSignal) =>
      request<AdminSummary>("GET", "/summary", undefined, signal),
    users: (filter: PageOptions = {}, signal?: AbortSignal) =>
      request<AdminUser[]>("GET", "/users" + toQuery(filter), undefined, signal),
    reports: (filter: ReportsFilter = {}, signal?: AbortSignal) =>
      request<AdminReport[]>("GET", "/reports" + toQuery(filter), undefined, signal),
    claims: (filter: ClaimsFilter = {}, signal?: AbortSignal) =>
      request<AdminClaim[]>("GET", "/claims" + toQuery(filter), undefined, signal),
    moderation: (filter: ModerationFilter = {}, signal?: AbortSignal) =>
      request<ModerationQueueItem[]>("GET", "/moderation" + toQuery(filter), undefined, signal),
    moderationDetail: (id: UUID, signal?: AbortSignal) =>
      request<ModerationDetail>("GET", "/moderation/" + encodeURIComponent(id), undefined, signal),
    decideModeration: (id: UUID, decision: ModerationDecision, signal?: AbortSignal) =>
      request<{ id: UUID; status: ModerationStatus; reviewerId: UUID; reviewedAtUtc: IsoUtc; note: string }>(
        "PUT", "/moderation/" + encodeURIComponent(id) + "/decision", decision, signal),
    changeVisibility: (id: UUID, input: VisibilityChange, signal?: AbortSignal) =>
      request<VisibilityChangeResult>(
        "PUT", "/reports/" + encodeURIComponent(id) + "/visibility", input, signal),
    roleAudit: (filter: PageOptions = {}, signal?: AbortSignal) =>
      request<RoleAuditEntry[]>("GET", "/audit" + toQuery(filter), undefined, signal),
    visibilityAudit: (filter: PageOptions = {}, signal?: AbortSignal) =>
      request<VisibilityAuditEntry[]>("GET", "/visibility-audit" + toQuery(filter), undefined, signal),
    changeRole: (id: UUID, role: UserRole, signal?: AbortSignal) =>
      request<RoleChangeResult>(
        "PUT", "/users/" + encodeURIComponent(id) + "/role", { role }, signal),
  };
}
