const moneyFormatters = new Map<string, Intl.NumberFormat>();

function moneyFormatter(currency: string, decimals: number): Intl.NumberFormat {
  const key = `${currency}-${decimals}`;
  let formatter = moneyFormatters.get(key);
  if (!formatter) {
    formatter = new Intl.NumberFormat('en-MY', {
      minimumFractionDigits: decimals,
      maximumFractionDigits: decimals,
    });
    moneyFormatters.set(key, formatter);
  }
  return formatter;
}

export function money(amount: number | null | undefined, currency = 'MYR', decimals = 2): string {
  const value = Number(amount ?? 0);
  return `${currency} ${moneyFormatter(currency, decimals).format(value)}`;
}

export function myr(amount: number | null | undefined, decimals = 2): string {
  return money(amount, 'MYR', decimals);
}

export function compactMoney(amount: number | null | undefined, currency = 'MYR'): string {
  const value = Number(amount ?? 0);
  const abs = Math.abs(value);
  if (abs >= 1_000_000) return `${currency} ${(value / 1_000_000).toFixed(1)}M`;
  if (abs >= 1_000) return `${currency} ${(value / 1_000).toFixed(1)}k`;
  return `${currency} ${value.toFixed(0)}`;
}

export function compactNumber(value: number | null | undefined): string {
  const amount = Number(value ?? 0);
  const abs = Math.abs(amount);
  if (abs >= 1_000_000) return `${(amount / 1_000_000).toFixed(1)}M`;
  if (abs >= 1_000) return `${(amount / 1_000).toFixed(1)}k`;
  return amount.toFixed(0);
}

export function formatDate(value: string | null | undefined): string {
  if (!value) return '—';
  const date = new Date(value.length <= 10 ? `${value}T00:00:00Z` : value);
  if (Number.isNaN(date.getTime())) return '—';
  return new Intl.DateTimeFormat('en-MY', {
    day: '2-digit',
    month: 'short',
    year: 'numeric',
    timeZone: value.length <= 10 ? 'UTC' : undefined,
  }).format(date);
}

export function formatDateTime(value: string | null | undefined): string {
  if (!value) return '—';
  const date = new Date(value);
  if (Number.isNaN(date.getTime())) return '—';
  return new Intl.DateTimeFormat('en-MY', {
    day: '2-digit',
    month: 'short',
    year: 'numeric',
    hour: '2-digit',
    minute: '2-digit',
  }).format(date);
}

export function timeAgo(value: string | null | undefined): string {
  if (!value) return '—';
  const date = new Date(value);
  if (Number.isNaN(date.getTime())) return '—';
  const seconds = Math.max(0, Math.floor((Date.now() - date.getTime()) / 1000));
  if (seconds < 60) return 'just now';
  const minutes = Math.floor(seconds / 60);
  if (minutes < 60) return `${minutes}m ago`;
  const hours = Math.floor(minutes / 60);
  if (hours < 24) return `${hours}h ago`;
  const days = Math.floor(hours / 24);
  if (days < 30) return `${days}d ago`;
  const months = Math.floor(days / 30);
  if (months < 12) return `${months}mo ago`;
  return `${Math.floor(months / 12)}y ago`;
}

const STATUS_LABELS: Record<string, string> = {
  SUBMITTED: 'Submitted',
  NEW: 'New',
  ASSIGNED: 'Assigned',
  UNDER_ASSESSMENT: 'Under assessment',
  PENDING_INFORMATION: 'Info requested',
  CUSTOMER_RESPONDS: 'Customer responded',
  ASSESSED: 'Assessed',
  PENDING_APPROVAL: 'Pending approval',
  APPROVED: 'Approved',
  REJECTED: 'Rejected',
  SETTLEMENT: 'In settlement',
  PAID: 'Partially paid',
  SETTLED: 'Settled',
};

export function statusLabel(status: string | null | undefined): string {
  if (!status) return '—';
  return STATUS_LABELS[status] ?? status.replaceAll('_', ' ').toLowerCase().replace(/\b\w/g, (c) => c.toUpperCase());
}

export function statusTone(status: string | null | undefined): string {
  switch (status) {
    case 'NEW':
    case 'SUBMITTED':
    case 'PAID':
      return 'info';
    case 'ASSIGNED':
      return 'neutral';
    case 'UNDER_ASSESSMENT':
    case 'ASSESSED':
    case 'CUSTOMER_RESPONDS':
      return 'warning';
    case 'PENDING_INFORMATION':
      return 'orange';
    case 'PENDING_APPROVAL':
      return 'purple';
    case 'APPROVED':
    case 'SETTLEMENT':
      return 'teal';
    case 'SETTLED':
      return 'success';
    case 'REJECTED':
      return 'danger';
    default:
      return 'neutral';
  }
}

export function priorityTone(priority: string | null | undefined): string {
  switch (priority) {
    case 'CRITICAL':
      return 'danger';
    case 'HIGH':
      return 'orange';
    case 'MEDIUM':
      return 'info';
    default:
      return 'neutral';
  }
}

export function titleCase(value: string | null | undefined): string {
  if (!value) return '—';
  return value
    .toLowerCase()
    .replaceAll('_', ' ')
    .replace(/\b\w/g, (c) => c.toUpperCase());
}

export function claimTypeLabel(value: string | null | undefined): string {
  return value === 'MOTOR' ? 'Motor' : value === 'PROPERTY' ? 'Property' : titleCase(value);
}

export function decisionLabel(value: string | null | undefined): string {
  switch (value) {
    case 'SubmittedForApproval':
      return 'Submitted for approval';
    case 'InfoRequested':
      return 'Information requested';
    case 'Assessment':
      return 'Assessment note';
    default:
      return titleCase(value);
  }
}

export function eventLabel(value: string | null | undefined): string {
  switch (value) {
    case 'ClaimSubmitted':
      return 'Claim submitted';
    case 'ReserveChanged':
      return 'Reserve changed';
    case 'ClaimApproved':
      return 'Claim approved';
    case 'ClaimRejected':
      return 'Claim rejected';
    case 'PaymentMade':
      return 'Payment made';
    case 'ClaimSettled':
      return 'Claim settled';
    default:
      return titleCase(value);
  }
}

export function marketCode(value: string | null | undefined): string {
  return value ?? '—';
}

export function marketName(code: string | null | undefined): string {
  const names: Record<string, string> = {
    MY: 'Malaysia',
    SG: 'Singapore',
    ID: 'Indonesia',
    TH: 'Thailand',
    PH: 'Philippines',
    VN: 'Vietnam',
    APAC: 'APAC',
  };
  return names[code ?? ''] ?? code ?? '—';
}

export const MARKETS = [
  { code: 'MY', name: 'Malaysia' },
  { code: 'SG', name: 'Singapore' },
  { code: 'ID', name: 'Indonesia' },
  { code: 'TH', name: 'Thailand' },
  { code: 'PH', name: 'Philippines' },
  { code: 'VN', name: 'Vietnam' },
];

export const CLAIM_STATUSES = [
  'NEW',
  'ASSIGNED',
  'UNDER_ASSESSMENT',
  'PENDING_INFORMATION',
  'CUSTOMER_RESPONDS',
  'PENDING_APPROVAL',
  'APPROVED',
  'SETTLEMENT',
  'PAID',
  'SETTLED',
  'REJECTED',
];

export function fileSize(bytes: number): string {
  if (bytes < 1024) return `${bytes} B`;
  if (bytes < 1024 * 1024) return `${(bytes / 1024).toFixed(0)} KB`;
  return `${(bytes / (1024 * 1024)).toFixed(1)} MB`;
}

export function initials(name: string | null | undefined): string {
  if (!name) return '?';
  return name
    .split(/\s+/)
    .filter(Boolean)
    .slice(0, 2)
    .map((part) => part[0]?.toUpperCase() ?? '')
    .join('');
}

export function apiErrorMessage(error: unknown): string {
  const err = error as { error?: { detail?: string; title?: string; message?: string; errors?: Record<string, string[]> }; message?: string };
  if (err?.error?.errors) {
    const first = Object.values(err.error.errors).flat()[0];
    if (first) return first;
  }
  return err?.error?.detail ?? err?.error?.message ?? err?.error?.title ?? err?.message ?? 'Something went wrong. Please try again.';
}
