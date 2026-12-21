import { HttpClient, HttpParams, HttpResponse } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { API_BASE } from './api.config';
import {
  AuthUser,
  ClaimDetail,
  ClaimSummary,
  CustomerClaimDetail,
  CustomerClaimSummary,
  CustomerDashboard,
  CustomerProfile,
  DocumentInfo,
  ExposureHistoryResponse,
  ExposureResponse,
  LoginResponse,
  ManagerDashboard,
  ManagerPerformance,
  ManagerWorkload,
  Officer,
  OfficerDashboard,
  PagedResult,
  Policy,
} from './models';

type QueryValue = string | number | boolean | null | undefined;

@Injectable({ providedIn: 'root' })
export class ApiService {
  private readonly http = inject(HttpClient);

  private params(query: Record<string, QueryValue>): HttpParams {
    let params = new HttpParams();
    for (const [key, value] of Object.entries(query)) {
      if (value !== null && value !== undefined && value !== '') {
        params = params.set(key, String(value));
      }
    }
    return params;
  }

  // Auth
  login(email: string, password: string): Observable<LoginResponse> {
    return this.http.post<LoginResponse>(`${API_BASE}/auth/login`, { email, password });
  }

  me(): Observable<AuthUser> {
    return this.http.get<AuthUser>(`${API_BASE}/auth/me`);
  }

  // Customer
  getCustomerProfile(): Observable<CustomerProfile> {
    return this.http.get<CustomerProfile>(`${API_BASE}/customers/me`);
  }

  getCustomerDashboard(): Observable<CustomerDashboard> {
    return this.http.get<CustomerDashboard>(`${API_BASE}/customers/me/dashboard`);
  }

  getMyPolicies(type?: string): Observable<Policy[]> {
    return this.http.get<Policy[]>(`${API_BASE}/policies/my`, { params: this.params({ type }) });
  }

  getMyClaims(query: { status?: string; page?: number; pageSize?: number } = {}): Observable<PagedResult<CustomerClaimSummary>> {
    return this.http.get<PagedResult<CustomerClaimSummary>>(`${API_BASE}/claims/my`, { params: this.params(query) });
  }

  submitClaim(body: {
    policyId: string;
    claimType: string;
    incidentDate: string;
    description: string;
    claimedAmount: number;
  }): Observable<CustomerClaimDetail> {
    return this.http.post<CustomerClaimDetail>(`${API_BASE}/claims`, body);
  }

  respondToInformation(claimId: string, message: string): Observable<CustomerClaimDetail> {
    return this.http.post<CustomerClaimDetail>(`${API_BASE}/claims/${claimId}/additional-information`, { message });
  }

  // Shared claim operations
  getClaim(id: string): Observable<ClaimDetail | CustomerClaimDetail> {
    return this.http.get<ClaimDetail | CustomerClaimDetail>(`${API_BASE}/claims/${id}`);
  }

  uploadDocument(claimId: string, file: File, documentType: string): Observable<DocumentInfo> {
    const form = new FormData();
    form.append('file', file);
    form.append('documentType', documentType);
    return this.http.post<DocumentInfo>(`${API_BASE}/claims/${claimId}/documents`, form);
  }

  downloadDocument(claimId: string, documentId: string): Observable<HttpResponse<Blob>> {
    return this.http.get(`${API_BASE}/claims/${claimId}/documents/${documentId}/download`, {
      observe: 'response',
      responseType: 'blob',
    });
  }

  // Claims officer
  getQueue(query: Record<string, QueryValue> = {}): Observable<PagedResult<ClaimSummary>> {
    return this.http.get<PagedResult<ClaimSummary>>(`${API_BASE}/claims/queue`, { params: this.params(query) });
  }

  getAssigned(query: Record<string, QueryValue> = {}): Observable<PagedResult<ClaimSummary>> {
    return this.http.get<PagedResult<ClaimSummary>>(`${API_BASE}/claims/assigned`, { params: this.params(query) });
  }

  getOfficerDashboard(): Observable<OfficerDashboard> {
    return this.http.get<OfficerDashboard>(`${API_BASE}/claims/officer/dashboard`);
  }

  pickupClaim(id: string): Observable<ClaimDetail> {
    return this.http.post<ClaimDetail>(`${API_BASE}/claims/${id}/pickup`, {});
  }

  assignClaim(id: string, officerId: string, notes?: string): Observable<ClaimDetail> {
    return this.http.post<ClaimDetail>(`${API_BASE}/claims/${id}/assign`, { officerId, notes });
  }

  assessClaim(id: string, body: { assessmentNotes: string; recommendedAmount?: number | null; submitForApproval: boolean }): Observable<ClaimDetail> {
    return this.http.post<ClaimDetail>(`${API_BASE}/claims/${id}/assess`, body);
  }

  requestInformation(id: string, message: string): Observable<ClaimDetail> {
    return this.http.post<ClaimDetail>(`${API_BASE}/claims/${id}/request-information`, { message });
  }

  updateReserve(id: string, body: { estimatedReserve: number; reason: string }): Observable<ClaimDetail> {
    return this.http.post<ClaimDetail>(`${API_BASE}/claims/${id}/reserve`, body);
  }

  approveClaim(id: string, body: { approvedAmount?: number | null; notes?: string }): Observable<ClaimDetail> {
    return this.http.post<ClaimDetail>(`${API_BASE}/claims/${id}/approve`, body);
  }

  rejectClaim(id: string, reason: string): Observable<ClaimDetail> {
    return this.http.post<ClaimDetail>(`${API_BASE}/claims/${id}/reject`, { reason });
  }

  beginSettlement(id: string): Observable<ClaimDetail> {
    return this.http.post<ClaimDetail>(`${API_BASE}/claims/${id}/settlement`, {});
  }

  recordPayment(id: string, body: { amount: number; paymentReference: string; paymentMethod?: string; notes?: string }): Observable<ClaimDetail> {
    return this.http.post<ClaimDetail>(`${API_BASE}/claims/${id}/payments`, body);
  }

  // Claims manager (all endpoints are CLAIMS_MANAGER-only on the API)
  getManagerDashboard(): Observable<ManagerDashboard> {
    return this.http.get<ManagerDashboard>(`${API_BASE}/manager/dashboard`);
  }

  getManagerWorkload(): Observable<ManagerWorkload> {
    return this.http.get<ManagerWorkload>(`${API_BASE}/manager/workload`);
  }

  getManagerPerformance(query: { from?: string; to?: string } = {}): Observable<ManagerPerformance> {
    return this.http.get<ManagerPerformance>(`${API_BASE}/manager/performance`, { params: this.params(query) });
  }

  getManagerOfficers(): Observable<Officer[]> {
    return this.http.get<Officer[]>(`${API_BASE}/manager/officers`);
  }

  getManagerClaims(query: Record<string, QueryValue> = {}): Observable<PagedResult<ClaimSummary>> {
    return this.http.get<PagedResult<ClaimSummary>>(`${API_BASE}/manager/claims`, { params: this.params(query) });
  }

  getManagerExposure(): Observable<ExposureResponse> {
    return this.http.get<ExposureResponse>(`${API_BASE}/manager/exposure`);
  }

  getManagerExposureHistory(query: Record<string, QueryValue> = {}): Observable<ExposureHistoryResponse> {
    return this.http.get<ExposureHistoryResponse>(`${API_BASE}/manager/exposure/history`, { params: this.params(query) });
  }
}
