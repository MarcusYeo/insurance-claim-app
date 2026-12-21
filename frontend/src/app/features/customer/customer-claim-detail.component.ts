import { Component, computed, inject, signal } from '@angular/core';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { MatSelectModule } from '@angular/material/select';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { ApiService } from '../../core/api.service';
import {
  apiErrorMessage,
  claimTypeLabel,
  decisionLabel,
  fileSize,
  formatDate,
  formatDateTime,
  marketName,
  money,
  statusLabel,
  statusTone,
  timeAgo,
} from '../../core/format';
import { CustomerClaimDetail, DocumentInfo } from '../../core/models';

@Component({
  selector: 'app-customer-claim-detail',
  imports: [
    RouterLink,
    ReactiveFormsModule,
    MatButtonModule,
    MatIconModule,
    MatFormFieldModule,
    MatInputModule,
    MatSelectModule,
    MatProgressSpinnerModule,
  ],
  template: `
    <div class="page">
      @if (claim(); as c) {
        <div class="page-header claim-page-header">
          <div>
            <a class="back-link" routerLink="/customer/claims"><mat-icon>arrow_back</mat-icon>Back to my claims</a>
            <div class="eyebrow">Claim details</div>
            <div class="title-with-chip">
              <h1>{{ c.claimNumber }}</h1>
              <span [class]="'chip chip-lg chip-' + statusTone(c.status)">{{ statusLabel(c.status) }}</span>
            </div>
            <p>{{ claimTypeLabel(c.claimType) }} claim · {{ c.policyNumber }} · {{ marketName(c.market) }}</p>
          </div>
          <div class="page-actions">
            <a mat-stroked-button routerLink="/customer/claims"><mat-icon>list</mat-icon>All claims</a>
          </div>
        </div>
      } @else if (loading()) {
        <div class="page-header">
          <div><div class="eyebrow">Claim details</div><h1>Loading claim…</h1></div>
        </div>
      }

      @if (createdBanner()) {
        <div class="alert alert-success"><mat-icon>check_circle</mat-icon><span>Claim submitted successfully. Upload supporting documents below to help us assess it faster.</span></div>
      }
      @if (actionError()) {
        <div class="alert alert-danger" role="alert"><mat-icon>error_outline</mat-icon><span>{{ actionError() }}</span></div>
      }
      @if (actionSuccess()) {
        <div class="alert alert-success"><mat-icon>check_circle</mat-icon><span>{{ actionSuccess() }}</span></div>
      }

      @if (loading()) {
        <div class="loading-state"><div class="spinner"></div><span>Loading claim details…</span></div>
      } @else if (error()) {
        <div class="empty-state card">
          <div class="empty-icon"><mat-icon>search_off</mat-icon></div>
          <h3>Claim unavailable</h3>
          <p>{{ error() }}</p>
          <a mat-flat-button color="primary" routerLink="/customer/claims">Back to my claims</a>
        </div>
      } @else if (claim(); as c) {
        <section class="card progress-card">
          <div class="progress-steps">
            @for (step of steps; track step; let i = $index) {
              <div class="progress-step" [class.done]="i < progressIndex()" [class.active]="i === progressIndex()" [class.rejected]="isRejected() && i === 2">
                <div class="progress-dot">
                  <mat-icon>{{ i < progressIndex() ? 'check' : isRejected() && i === 2 ? 'close' : stepIcons[i] }}</mat-icon>
                </div>
                <span>{{ isRejected() && i === 2 ? 'Rejected' : step }}</span>
              </div>
            }
          </div>
          <div class="progress-note">{{ progressMessage() }}</div>
        </section>

        <div class="summary-strip">
          <div class="summary-item">
            <span class="detail-label">Claimed amount</span>
            <strong>{{ money(c.claimedAmount, c.currency) }}</strong>
            @if (c.currency !== 'MYR') { <small>≈ {{ money(c.claimedAmountMyr, 'MYR') }}</small> }
          </div>
          <div class="summary-item">
            <span class="detail-label">Approved amount</span>
            <strong>{{ c.approvedAmount > 0 ? money(c.approvedAmount, c.currency) : 'Pending decision' }}</strong>
            @if (c.approvedAmount > 0 && c.currency !== 'MYR') { <small>≈ {{ money(c.approvedAmountMyr, 'MYR') }}</small> }
          </div>
          <div class="summary-item">
            <span class="detail-label">Total paid</span>
            <strong>{{ money(c.totalPaid, c.currency) }}</strong>
            @if (c.totalPaid > 0 && c.currency !== 'MYR') { <small>≈ {{ money(c.totalPaidMyr, 'MYR') }}</small> }
          </div>
          <div class="summary-item">
            <span class="detail-label">Policy</span>
            <strong>{{ c.policyNumber }}</strong>
            <small>{{ c.policy.productName }}</small>
          </div>
          <div class="summary-item">
            <span class="detail-label">Incident date</span>
            <strong>{{ formatDate(c.incidentDate) }}</strong>
            <small>Submitted {{ formatDate(c.createdAt) }}</small>
          </div>
        </div>

        <div class="content-grid content-grid-wide">
          <div class="stack">
            @if (c.status === 'PENDING_INFORMATION') {
              <section class="card action-required-card">
                <div class="action-required-head">
                  <div class="callout-icon"><mat-icon>mark_email_unread</mat-icon></div>
                  <div>
                    <div class="eyebrow red">Action required</div>
                    <h2>We need more information</h2>
                    <p class="muted">{{ formatDateTime(c.infoRequestedAt) }}</p>
                  </div>
                </div>
                <div class="message-box">
                  <span class="message-label">Message from your Claims Officer</span>
                  <p>{{ c.infoRequestMessage }}</p>
                </div>
                <form [formGroup]="responseForm" (ngSubmit)="submitResponse()" class="form-stack">
                  <mat-form-field appearance="outline" class="full-width">
                    <mat-label>Your response</mat-label>
                    <textarea matInput rows="4" formControlName="message" maxlength="4000" placeholder="Provide the requested details or explain what you have uploaded…"></textarea>
                    @if (responseForm.controls.message.touched && responseForm.controls.message.invalid) {
                      <mat-error>Please enter a response of at least 2 characters.</mat-error>
                    }
                  </mat-form-field>
                  <div class="form-actions">
                    <span class="muted-note"><mat-icon>upload_file</mat-icon>You can attach files in the Supporting documents section below.</span>
                    <button mat-flat-button color="primary" type="submit" [disabled]="busy()">
                      @if (busy()) { <mat-spinner diameter="18"></mat-spinner> } @else { <mat-icon>send</mat-icon> }
                      Send response
                    </button>
                  </div>
                </form>
              </section>
            }

            @if (c.customerResponseMessage) {
              <section class="card">
                <div class="card-header">
                  <div><h2>Your response</h2><p>Sent {{ formatDateTime(c.customerRespondedAt) }}</p></div>
                  <span class="chip chip-info">Received</span>
                </div>
                <div class="message-box neutral"><p>{{ c.customerResponseMessage }}</p></div>
              </section>
            }

            <section class="card">
              <div class="card-header"><div><h2>Claim details</h2><p>What you told us about the incident.</p></div></div>
              <p class="description-text">{{ c.description }}</p>
              <div class="detail-grid">
                <div class="detail-item"><span class="detail-label">Policy</span><span class="detail-value">{{ c.policyNumber }} · {{ c.policy.productName }}</span></div>
                <div class="detail-item"><span class="detail-label">Insured risk</span><span class="detail-value">{{ c.policy.riskDescription }}</span></div>
                <div class="detail-item"><span class="detail-label">Coverage period</span><span class="detail-value">{{ formatDate(c.policy.startDate) }} – {{ formatDate(c.policy.endDate) }}</span></div>
                <div class="detail-item"><span class="detail-label">Incident date</span><span class="detail-value">{{ formatDate(c.incidentDate) }}</span></div>
                <div class="detail-item"><span class="detail-label">Market</span><span class="detail-value">{{ marketName(c.market) }} ({{ c.market }})</span></div>
                <div class="detail-item"><span class="detail-label">Last updated</span><span class="detail-value">{{ timeAgo(c.updatedAt) }}</span></div>
              </div>
            </section>

            <section class="card">
              <div class="card-header">
                <div><h2>Supporting documents</h2><p>Photographs, reports, quotations and invoices.</p></div>
                <span class="count-badge">{{ c.documents.length }}</span>
              </div>

              @if (c.documents.length === 0) {
                <div class="inline-empty"><mat-icon>folder_open</mat-icon><span>No documents uploaded yet.</span></div>
              } @else {
                <div class="document-list">
                  @for (doc of c.documents; track doc.id) {
                    <div class="document-row">
                      <div class="document-icon"><mat-icon>description</mat-icon></div>
                      <div class="document-meta">
                        <strong>{{ doc.fileName }}</strong>
                        <span>{{ doc.documentType }} · {{ fileSize(doc.fileSize) }} · {{ doc.uploadedByName }} · {{ formatDateTime(doc.uploadedAt) }}</span>
                      </div>
                      <button mat-stroked-button type="button" (click)="download(doc)" [disabled]="busy()">
                        <mat-icon>download</mat-icon>Download
                      </button>
                    </div>
                  }
                </div>
              }

              @if (!isClosed()) {
                <div class="upload-panel">
                  <div class="upload-panel-title"><mat-icon>cloud_upload</mat-icon><strong>Upload a document</strong></div>
                  <div class="upload-controls">
                    <mat-form-field appearance="outline" class="doc-type-field">
                      <mat-label>Document type</mat-label>
                      <mat-select [value]="docType()" (selectionChange)="docType.set($event.value)">
                        @for (type of documentTypes; track type) {
                          <mat-option [value]="type">{{ type }}</mat-option>
                        }
                      </mat-select>
                    </mat-form-field>
                    <input #fileInput type="file" class="native-file-input" accept=".pdf,.jpg,.jpeg,.png,.webp,.doc,.docx,.txt" (change)="onFileSelected($event)" />
                    <button mat-stroked-button type="button" class="choose-file-button" (click)="fileInput.click()">
                      <mat-icon>attach_file</mat-icon>{{ selectedFile()?.name || 'Choose file' }}
                    </button>
                    <button mat-flat-button color="primary" type="button" (click)="upload(fileInput)" [disabled]="uploading() || !selectedFile()">
                      @if (uploading()) { <mat-spinner diameter="18"></mat-spinner> } @else { <mat-icon>upload</mat-icon> }
                      Upload
                    </button>
                  </div>
                  <p class="upload-hint">PDF, JPG, PNG, WEBP, DOC, DOCX or TXT · up to 10 MB per file.</p>
                </div>
              } @else {
                <p class="muted-note"><mat-icon>lock</mat-icon>This claim is closed. Additional documents can no longer be uploaded.</p>
              }
            </section>

            <section class="card">
              <div class="card-header"><div><h2>Assessment updates</h2><p>Notes recorded while your claim is reviewed.</p></div></div>
              @if (c.assessments.length === 0) {
                <div class="inline-empty"><mat-icon>fact_check</mat-icon><span>No assessment updates yet. A Claims Officer will review your claim shortly.</span></div>
              } @else {
                <div class="timeline">
                  @for (item of c.assessments; track item.id) {
                    <div class="timeline-item">
                      <div class="timeline-dot"><mat-icon>{{ item.decision === 'Rejected' ? 'close' : item.decision === 'Approved' ? 'check' : 'edit_note' }}</mat-icon></div>
                      <div class="timeline-body">
                        <div class="timeline-head">
                          <strong>{{ decisionLabel(item.decision) }}</strong>
                          <span>{{ formatDateTime(item.createdAt) }}</span>
                        </div>
                        <p>{{ item.assessmentNotes }}</p>
                        <div class="timeline-foot">
                          <span>{{ item.assessorName }}</span>
                          @if (item.recommendedAmount) { <span>Recommended: {{ money(item.recommendedAmount, c.currency) }}</span> }
                        </div>
                      </div>
                    </div>
                  }
                </div>
              }
            </section>

            <section class="card">
              <div class="card-header"><div><h2>Claim activity</h2><p>Status changes and actions on your claim.</p></div></div>
              <div class="timeline compact">
                @for (item of c.activities; track item.id) {
                  <div class="timeline-item">
                    <div class="timeline-dot muted-dot"><mat-icon>history</mat-icon></div>
                    <div class="timeline-body">
                      <div class="timeline-head">
                        <strong>{{ item.action }}</strong>
                        <span>{{ formatDateTime(item.createdAt) }}</span>
                      </div>
                      @if (item.notes) { <p>{{ item.notes }}</p> }
                      <div class="timeline-foot"><span>{{ item.performedByName }}</span>@if (item.toStatus) { <span [class]="'chip chip-sm chip-' + statusTone(item.toStatus)">{{ statusLabel(item.toStatus) }}</span> }</div>
                    </div>
                  </div>
                }
              </div>
            </section>
          </div>

          <aside class="stack">
            <section class="card decision-card" [class.decision-rejected]="c.status === 'REJECTED'" [class.decision-approved]="c.approvedAmount > 0 && c.status !== 'REJECTED'">
              @if (c.status === 'REJECTED') {
                <div class="decision-icon rejected"><mat-icon>block</mat-icon></div>
                <h2>Claim rejected</h2>
                <p class="muted">Decision recorded {{ formatDateTime(c.rejectedAt) }}</p>
                <div class="message-box danger"><span class="message-label">Reason</span><p>{{ c.rejectionReason }}</p></div>
              } @else if (c.approvedAmount > 0) {
                <div class="decision-icon approved"><mat-icon>verified</mat-icon></div>
                <h2>Claim approved</h2>
                <p class="muted">Approved {{ formatDateTime(c.approvedAt) }}</p>
                <div class="decision-amount">{{ money(c.approvedAmount, c.currency) }}</div>
                @if (c.currency !== 'MYR') { <p class="muted center">≈ {{ money(c.approvedAmountMyr, 'MYR') }}</p> }
                <div class="payment-summary">
                  <div><span>Total paid</span><strong>{{ money(c.totalPaid, c.currency) }}</strong></div>
                  <div><span>Outstanding balance</span><strong>{{ money(c.approvedAmount - c.totalPaid, c.currency) }}</strong></div>
                </div>
                @if (c.status === 'SETTLED') {
                  <div class="settled-banner"><mat-icon>task_alt</mat-icon><span>Settled on {{ formatDate(c.settledAt) }}. This claim is closed.</span></div>
                } @else {
                  <p class="muted small">Your payment is being processed. Payments recorded so far are shown below.</p>
                }
              } @else {
                <div class="decision-icon pending"><mat-icon>hourglass_top</mat-icon></div>
                <h2>Decision pending</h2>
                <p class="muted">Your claim is being reviewed. You will see the decision here as soon as it is recorded.</p>
              }
            </section>

            @if (c.payments.length > 0) {
              <section class="card">
                <div class="card-header"><div><h2>Settlement payments</h2><p>Payments made against your claim.</p></div></div>
                <div class="payment-list">
                  @for (payment of c.payments; track payment.id) {
                    <div class="payment-row">
                      <div class="payment-icon"><mat-icon>payments</mat-icon></div>
                      <div class="payment-meta">
                        <strong>{{ money(payment.amount, payment.currency) }}</strong>
                        <span>{{ payment.paymentReference }} · {{ payment.paymentMethod }}</span>
                        <small>{{ formatDateTime(payment.paidAt) }} · recorded by {{ payment.recordedByName }}</small>
                      </div>
                    </div>
                  }
                </div>
                <div class="payment-total"><span>Total paid</span><strong>{{ money(c.totalPaid, c.currency) }}</strong></div>
              </section>
            }

            <section class="callout callout-info">
              <div class="callout-icon"><mat-icon>support_agent</mat-icon></div>
              <div>
                <strong>Need help with this claim?</strong>
                <p>Quote <strong>{{ c.claimNumber }}</strong> when contacting Chubb APAC claims support. Your Claims Officer updates this page whenever the status changes.</p>
              </div>
            </section>
          </aside>
        </div>
      }
    </div>
  `,
})
export class CustomerClaimDetailComponent {
  private readonly api = inject(ApiService);
  private readonly route = inject(ActivatedRoute);
  private readonly fb = inject(FormBuilder);

  readonly loading = signal(true);
  readonly error = signal<string | null>(null);
  readonly actionError = signal<string | null>(null);
  readonly actionSuccess = signal<string | null>(null);
  readonly busy = signal(false);
  readonly uploading = signal(false);
  readonly claim = signal<CustomerClaimDetail | null>(null);
  readonly createdBanner = signal(false);
  readonly selectedFile = signal<File | null>(null);
  readonly docType = signal('Photographs');

  readonly steps = ['Submitted', 'In review', 'Decision', 'Settlement', 'Settled'];
  readonly stepIcons = ['send', 'search', 'gavel', 'payments', 'task_alt'];
  readonly documentTypes = ['Photographs', 'Police report', 'Repair estimate', 'Invoice / receipt', 'Medical report', 'Proof of loss', 'Supporting document'];

  readonly responseForm = this.fb.nonNullable.group({
    message: ['', [Validators.required, Validators.minLength(2), Validators.maxLength(4000)]],
  });

  readonly progressIndex = computed(() => {
    const status = this.claim()?.status;
    switch (status) {
      case 'SUBMITTED':
      case 'NEW':
      case 'ASSIGNED':
      case 'UNDER_ASSESSMENT':
      case 'PENDING_INFORMATION':
      case 'CUSTOMER_RESPONDS':
      case 'ASSESSED':
      case 'PENDING_APPROVAL':
        return 1;
      case 'APPROVED':
      case 'REJECTED':
        return 2;
      case 'SETTLEMENT':
      case 'PAID':
        return 3;
      case 'SETTLED':
        return 4;
      default:
        return 0;
    }
  });

  readonly isRejected = computed(() => this.claim()?.status === 'REJECTED');
  readonly isClosed = computed(() => ['REJECTED', 'SETTLED'].includes(this.claim()?.status ?? ''));

  readonly progressMessage = computed(() => {
    const status = this.claim()?.status;
    switch (status) {
      case 'NEW':
        return 'Your claim has been received and is waiting in the incoming claims queue.';
      case 'ASSIGNED':
        return 'A Claims Officer has been assigned and will begin the review shortly.';
      case 'UNDER_ASSESSMENT':
      case 'ASSESSED':
      case 'CUSTOMER_RESPONDS':
        return 'Your claim is under assessment. We are reviewing your policy, documents and loss estimate.';
      case 'PENDING_INFORMATION':
        return 'We need more information from you to continue the assessment. Please respond below.';
      case 'PENDING_APPROVAL':
        return 'The assessment is complete and your claim is awaiting approval.';
      case 'APPROVED':
        return 'Your claim has been approved. Settlement will begin shortly.';
      case 'SETTLEMENT':
        return 'Your approved settlement is being processed.';
      case 'PAID':
        return 'A partial payment has been made. The remaining balance is being processed.';
      case 'SETTLED':
        return 'Your claim has been settled in full and is now closed.';
      case 'REJECTED':
        return 'Your claim has been assessed and could not be approved under the policy.';
      default:
        return 'Track the progress of your claim here.';
    }
  });

  readonly claimTypeLabel = claimTypeLabel;
  readonly decisionLabel = decisionLabel;
  readonly formatDate = formatDate;
  readonly formatDateTime = formatDateTime;
  readonly fileSize = fileSize;
  readonly marketName = marketName;
  readonly money = money;
  readonly statusLabel = statusLabel;
  readonly statusTone = statusTone;
  readonly timeAgo = timeAgo;

  async ngOnInit(): Promise<void> {
    this.createdBanner.set(this.route.snapshot.queryParamMap.get('created') === '1');
    await this.load();
  }

  onFileSelected(event: Event): void {
    const input = event.target as HTMLInputElement;
    this.selectedFile.set(input.files?.[0] ?? null);
    this.actionError.set(null);
  }

  async submitResponse(): Promise<void> {
    const claim = this.claim();
    if (!claim || this.busy()) return;
    this.responseForm.markAllAsTouched();
    if (this.responseForm.invalid) return;
    this.busy.set(true);
    this.actionError.set(null);
    this.actionSuccess.set(null);
    try {
      const updated = await firstValueFrom(this.api.respondToInformation(claim.id, this.responseForm.controls.message.value.trim()));
      this.claim.set(updated);
      this.responseForm.reset({ message: '' });
      this.actionSuccess.set('Your response has been sent to the Claims Officer.');
    } catch (err) {
      this.actionError.set(apiErrorMessage(err));
    } finally {
      this.busy.set(false);
    }
  }

  async upload(fileInput: HTMLInputElement): Promise<void> {
    const claim = this.claim();
    const file = this.selectedFile();
    if (!claim || !file || this.uploading()) return;
    this.uploading.set(true);
    this.actionError.set(null);
    this.actionSuccess.set(null);
    try {
      await firstValueFrom(this.api.uploadDocument(claim.id, file, this.docType()));
      await this.load(false);
      this.selectedFile.set(null);
      fileInput.value = '';
      this.actionSuccess.set(`${file.name} uploaded successfully.`);
    } catch (err) {
      this.actionError.set(apiErrorMessage(err));
    } finally {
      this.uploading.set(false);
    }
  }

  async download(doc: DocumentInfo): Promise<void> {
    const claim = this.claim();
    if (!claim) return;
    this.actionError.set(null);
    try {
      const response = await firstValueFrom(this.api.downloadDocument(claim.id, doc.id));
      const blob = response.body;
      if (!blob) throw new Error('Empty file');
      const url = URL.createObjectURL(blob);
      const anchor = document.createElement('a');
      anchor.href = url;
      anchor.download = doc.fileName;
      anchor.click();
      URL.revokeObjectURL(url);
    } catch (err) {
      this.actionError.set(apiErrorMessage(err));
    }
  }

  private async load(showSpinner = true): Promise<void> {
    const id = this.route.snapshot.paramMap.get('id');
    if (!id) {
      this.error.set('Claim reference is missing.');
      this.loading.set(false);
      return;
    }
    if (showSpinner) this.loading.set(true);
    this.error.set(null);
    try {
      const claim = (await firstValueFrom(this.api.getClaim(id))) as CustomerClaimDetail;
      this.claim.set(claim);
    } catch (err) {
      this.error.set(apiErrorMessage(err));
    } finally {
      this.loading.set(false);
    }
  }
}
