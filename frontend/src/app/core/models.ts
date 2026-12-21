export type UserRole = 'CUSTOMER' | 'CLAIMS_OFFICER' | 'CLAIMS_MANAGER';

export interface AuthUser {
  id: string;
  email: string;
  fullName: string;
  role: UserRole;
  customerId?: string;
  officerId?: string;
  market?: string;
}

export interface LoginResponse {
  accessToken: string;
  tokenType: string;
  expiresAt: string;
  user: AuthUser;
}

export interface Policy {
  id: string;
  policyNumber: string;
  policyType: string;
  productName: string;
  market: string;
  currency: string;
  riskDescription: string;
  coverageLimit: number;
  coverageLimitMyr: number;
  excess: number;
  startDate: string;
  endDate: string;
  isActive: boolean;
  isCurrentlyActive: boolean;
  status: string;
  claimsCount: number;
}

export interface CustomerProfile {
  id: string;
  userId: string;
  fullName: string;
  email: string;
  phone: string;
  market: string;
  memberSince: string;
  activePolicies: number;
  totalPolicies: number;
}

export interface DocumentInfo {
  id: string;
  claimId: string;
  fileName: string;
  contentType: string;
  fileSize: number;
  documentType: string;
  uploadedByName: string;
  uploadedAt: string;
}

export interface Assessment {
  id: string;
  assessorName: string;
  assessmentNotes: string;
  recommendedAmount?: number | null;
  decision: string;
  createdAt: string;
}

export interface Payment {
  id: string;
  amount: number;
  currency: string;
  amountMyr: number;
  paymentReference: string;
  paymentMethod: string;
  notes?: string | null;
  recordedByName: string;
  paidAt: string;
}

export interface ReserveHistory {
  id: string;
  previousReserve: number;
  newReserve: number;
  reason: string;
  changedByName: string;
  changedAt: string;
}

export interface Activity {
  id: string;
  fromStatus?: string | null;
  toStatus?: string | null;
  action: string;
  notes?: string | null;
  performedByName: string;
  createdAt: string;
}

export interface CustomerClaimSummary {
  id: string;
  claimNumber: string;
  claimType: string;
  market: string;
  currency: string;
  policyId: string;
  policyNumber: string;
  incidentDate: string;
  description: string;
  claimedAmount: number;
  claimedAmountMyr: number;
  approvedAmount: number;
  totalPaid: number;
  status: string;
  createdAt: string;
  updatedAt: string;
}

export interface CustomerClaimDetail extends CustomerClaimSummary {
  policy: Policy;
  documents: DocumentInfo[];
  assessments: Assessment[];
  payments: Payment[];
  activities: Activity[];
  infoRequestMessage?: string | null;
  infoRequestedAt?: string | null;
  customerResponseMessage?: string | null;
  customerRespondedAt?: string | null;
  approvedAt?: string | null;
  rejectedAt?: string | null;
  rejectionReason?: string | null;
  settledAt?: string | null;
  approvedAmountMyr: number;
  totalPaidMyr: number;
}

export interface CustomerDashboard {
  activePolicies: number;
  totalSubmittedClaims: number;
  underAssessmentClaims: number;
  pendingInformationClaims: number;
  approvedClaims: number;
  rejectedClaims: number;
  settledClaims: number;
  recentClaims: CustomerClaimSummary[];
}

export interface CustomerSummary {
  id: string;
  fullName: string;
  email: string;
  phone: string;
  market: string;
}

export interface ClaimSummary {
  id: string;
  claimNumber: string;
  claimType: string;
  market: string;
  currency: string;
  incidentDate: string;
  description: string;
  claimedAmount: number;
  claimedAmountMyr: number;
  estimatedReserve: number;
  estimatedReserveMyr: number;
  approvedAmount: number;
  approvedAmountMyr: number;
  totalPaid: number;
  totalPaidMyr: number;
  outstandingExposure: number;
  outstandingExposureMyr: number;
  status: string;
  priority: string;
  customerId: string;
  customerName: string;
  policyId: string;
  policyNumber: string;
  assignedOfficerId?: string | null;
  assignedOfficerName?: string | null;
  createdAt: string;
  updatedAt: string;
  assignedAt?: string | null;
  isOverdue: boolean;
  daysOpen: number;
}

export interface ClaimDetail extends ClaimSummary {
  customer: CustomerSummary;
  policy: Policy;
  documents: DocumentInfo[];
  assessments: Assessment[];
  payments: Payment[];
  reserveHistory: ReserveHistory[];
  activities: Activity[];
  infoRequestMessage?: string | null;
  infoRequestedAt?: string | null;
  customerResponseMessage?: string | null;
  customerRespondedAt?: string | null;
  approvedAt?: string | null;
  approvedByUserId?: string | null;
  rejectedAt?: string | null;
  rejectionReason?: string | null;
  settledAt?: string | null;
  version: number;
}

export interface OfficerDashboard {
  totalAssignedClaims: number;
  newClaimsInQueue: number;
  underAssessmentClaims: number;
  pendingDocumentsClaims: number;
  pendingApprovalClaims: number;
  overdueClaims: number;
  highValueClaims: number;
  approvalLimitMyr: number;
}

export interface Officer {
  id: string;
  fullName: string;
  email: string;
  market: string;
  approvalLimitMyr: number;
  isActive: boolean;
}

export interface PagedResult<T> {
  items: T[];
  page: number;
  pageSize: number;
  totalCount: number;
  totalPages: number;
}

export interface StatusCount {
  status: string;
  count: number;
}

export interface MarketBreakdown {
  market: string;
  count: number;
  claimedMyr: number;
  reserveMyr: number;
  paidMyr: number;
  exposureMyr: number;
}

export interface ClaimTypeBreakdown {
  claimType: string;
  count: number;
  claimedMyr: number;
  reserveMyr: number;
  paidMyr: number;
  exposureMyr: number;
}

export interface ManagerDashboard {
  totalClaims: number;
  newClaims: number;
  outstandingClaims: number;
  pendingApprovalClaims: number;
  overdueClaims: number;
  highValueClaims: number;
  settledClaims: number;
  rejectedClaims: number;
  totalClaimedMyr: number;
  totalEstimatedReservesMyr: number;
  totalPaymentsMyr: number;
  totalApprovedMyr: number;
  averageProcessingDays: number;
  decidedClaims: number;
  outstandingLiabilityExposureMyr: number;
  lastExposureUpdateAt?: string | null;
  reportingCurrency: string;
  claimsByStatus: StatusCount[];
  claimsByMarket: MarketBreakdown[];
  claimsByType: ClaimTypeBreakdown[];
  recentHighValueClaims: ClaimSummary[];
}

export interface OfficerWorkload {
  officerId: string;
  officerName: string;
  email: string;
  market: string;
  approvalLimitMyr: number;
  activeClaims: number;
  underAssessmentClaims: number;
  pendingInformationClaims: number;
  pendingApprovalClaims: number;
  overdueClaims: number;
  highValueClaims: number;
  closedClaims: number;
  totalReserveMyr: number;
  totalPaidMyr: number;
  outstandingExposureMyr: number;
}

export interface ManagerWorkload {
  unassignedNewClaims: number;
  totalActiveClaims: number;
  generatedAt: string;
  officers: OfficerWorkload[];
}

export interface OfficerPerformance {
  officerId: string;
  officerName: string;
  totalClaimsHandled: number;
  approved: number;
  rejected: number;
  settled: number;
  active: number;
  approvalRate: number;
  averageProcessingDays: number;
  totalApprovedMyr: number;
  totalPaidMyr: number;
}

export interface ManagerPerformance {
  from?: string | null;
  to?: string | null;
  teamAverageProcessingDays: number;
  teamApprovalRate: number;
  totalDecidedClaims: number;
  officers: OfficerPerformance[];
}

export interface ExposureSummary {
  claimCount: number;
  openClaimCount: number;
  claimedMyr: number;
  estimatedReserveMyr: number;
  approvedMyr: number;
  totalPaidMyr: number;
  outstandingExposureMyr: number;
  lastUpdatedAt?: string | null;
}

export interface MarketExposure {
  market: string;
  claimCount: number;
  claimedMyr: number;
  estimatedReserveMyr: number;
  approvedMyr: number;
  totalPaidMyr: number;
  outstandingExposureMyr: number;
}

export interface ClaimTypeExposure {
  claimType: string;
  claimCount: number;
  claimedMyr: number;
  estimatedReserveMyr: number;
  approvedMyr: number;
  totalPaidMyr: number;
  outstandingExposureMyr: number;
}

export interface StatusExposure {
  status: string;
  claimCount: number;
  claimedMyr: number;
  estimatedReserveMyr: number;
  approvedMyr: number;
  totalPaidMyr: number;
  outstandingExposureMyr: number;
}

export interface ClaimExposure {
  claimId: string;
  claimNumber: string;
  market: string;
  claimType: string;
  status: string;
  currency: string;
  version: number;
  claimedAmount: number;
  estimatedReserve: number;
  approvedAmount: number;
  totalPaid: number;
  outstandingExposure: number;
  claimedAmountMyr: number;
  estimatedReserveMyr: number;
  approvedAmountMyr: number;
  totalPaidMyr: number;
  outstandingExposureMyr: number;
  lastEventAt: string;
  lastProcessedAt: string;
}

export interface ExposureResponse {
  reportingCurrency: string;
  summary: ExposureSummary;
  byMarket: MarketExposure[];
  byClaimType: ClaimTypeExposure[];
  byStatus: StatusExposure[];
  byClaim: ClaimExposure[];
}

export interface ExposureHistoryItem {
  eventId: string;
  claimId: string;
  claimNumber: string;
  eventType: string;
  version: number;
  market: string;
  claimType: string;
  status: string;
  currency: string;
  estimatedReserveMyr: number;
  approvedAmountMyr: number;
  totalPaidMyr: number;
  outstandingExposureMyr: number;
  occurredAt: string;
  processedAt: string;
}

export interface ExposureTrendPoint {
  date: string;
  estimatedReserveMyr: number;
  totalPaidMyr: number;
  outstandingExposureMyr: number;
  events: number;
}

export interface ExposureHistoryResponse {
  reportingCurrency: string;
  lastUpdatedAt?: string | null;
  trend: ExposureTrendPoint[];
  events: PagedResult<ExposureHistoryItem>;
}
