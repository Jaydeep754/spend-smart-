import sys
import re

with open('clean_base_index.cshtml', 'r', encoding='utf-8') as f:
    content = f.read()

# ---------------------------------------------------------------------------
# 1. Update Fixed Deposits Table in UI
# ---------------------------------------------------------------------------
fd_table_target = '''            else
            {
                <div class="table-responsive">
                    <table class="table table-hover align-middle mb-0">
                        <thead class="table-light">
                            <tr>
                                <th>Institution & Name</th>
                                <th>Principal</th>
                                <th>Interest Rate</th>
                                <th>Tenure & Maturity Date</th>
                                <th>Expected Maturity</th>
                                <th>Status</th>
                                <th class="text-end">Actions</th>
                            </tr>
                        </thead>
                        <tbody>
                            @foreach (var fd in Model.FixedDeposits)
                            {
                                <tr>
                                    <td>
                                        <strong>@fd.Name</strong>
                                        <small class="d-block text-muted">@fd.InstitutionName · Funded from @(fd.CashAccount?.Name ?? "Cash")</small>
                                    </td>
                                    <td class="fw-bold">₹ @fd.PrincipalAmount.ToString("N2")</td>
                                    <td><span class="badge bg-info-subtle text-info border">@fd.AnnualInterestRate% p.a.</span></td>
                                    <td>
                                        <div>@fd.MaturityDate.ToString("dd MMM yyyy")</div>
                                        <small class="text-muted">Opened: @fd.OpeningDate.ToString("dd MMM yyyy")</small>
                                    </td>
                                    <td class="fw-bold text-success">₹ @fd.ExpectedMaturityAmount.ToString("N2")</td>
                                    <td>
                                        <span class="badge @(fd.Status == "Active" ? "bg-success" : "bg-secondary")">@fd.Status</span>
                                    </td>
                                    <td class="text-end">
                                        <div class="d-flex align-items-center justify-content-end gap-1 flex-wrap">
                                            @if (fd.Status == "Active" && Model.IsAuthenticated)
                                            {
                                                <form asp-action="RedeemFD" method="post" class="d-inline"
                                                      onsubmit="return confirm('Record maturity payout of ₹@fd.ExpectedMaturityAmount.ToString("N2") into @(fd.CashAccount?.Name ?? "Account")?');">
                                                    @Html.AntiForgeryToken()
                                                    <input type="hidden" name="id" value="@fd.Id" />
                                                    <button type="submit" class="btn btn-sm btn-outline-success py-1 px-2" title="Record Maturity Payout">
                                                        <i class="bi bi-cash-stack"></i> Redeem
                                                    </button>
                                                </form>
                                                <button type="button" class="btn btn-sm btn-outline-primary py-1 px-2" data-bs-toggle="modal" data-bs-target="#editFDModal-@fd.Id" title="Modify Fixed Deposit">
                                                    <i class="bi bi-pencil-square"></i> Edit
                                                </button>
                                            }
                                            else if (fd.Status == "Matured")
                                            {
                                                <small class="text-muted me-2">Matured @fd.MaturedAt?.ToString("dd MMM yyyy")</small>
                                            }

                                            @if (Model.IsAuthenticated)
                                            {
                                                <button type="button" class="btn btn-sm btn-outline-danger py-1 px-2" data-bs-toggle="modal" data-bs-target="#deleteFDModal-@fd.Id" title="Delete Fixed Deposit">
                                                    <i class="bi bi-trash"></i> Delete
                                                </button>
                                            }
                                        </div>
                                    </td>
                                </tr>
                            }
                        </tbody>
                    </table>
                </div>
            }'''

fd_table_replacement = '''            else
            {
                <div class="table-responsive">
                    <table class="table table-hover align-middle mb-0">
                        <thead class="table-light">
                            <tr>
                                <th>Institution & Name</th>
                                <th>Principal</th>
                                <th>Interest & Method</th>
                                <th>Tenure & Maturity</th>
                                <th>Maturity / Settlement</th>
                                <th>Status</th>
                                <th class="text-end">Actions</th>
                            </tr>
                        </thead>
                        <tbody>
                            @foreach (var fd in Model.FixedDeposits)
                            {
                                <tr>
                                    <td>
                                        <strong>@fd.Name</strong>
                                        <small class="d-block text-muted">@fd.InstitutionName · Funded: @(fd.CashAccount?.Name ?? "Cash")</small>
                                        @if (!string.IsNullOrWhiteSpace(fd.BankReferenceNumber))
                                        {
                                            <span class="badge bg-light text-secondary border mt-1"><i class="bi bi-hash"></i> Ref: @fd.BankReferenceNumber</span>
                                        }
                                    </td>
                                    <td class="fw-bold">₹ @fd.PrincipalAmount.ToString("N2")</td>
                                    <td>
                                        <div><span class="badge bg-info-subtle text-info border">@fd.AnnualInterestRate% p.a.</span></div>
                                        <span class="badge bg-light text-dark border mt-1">@fd.InterestCalculationMethod @(fd.CompoundingFrequency != null ? $"({fd.CompoundingFrequency})" : "")</span>
                                        <small class="d-block text-muted" style="font-size: 0.75rem;">@fd.InterestPayoutFrequency</small>
                                    </td>
                                    <td>
                                        <div>@fd.MaturityDate.ToString("dd MMM yyyy")</div>
                                        <small class="text-muted">Opened: @fd.OpeningDate.ToString("dd MMM yyyy")</small>
                                    </td>
                                    <td>
                                        @if (fd.Status == "Active")
                                        {
                                            <div class="fw-bold text-success">₹ @fd.ExpectedMaturityAmount.ToString("N2")</div>
                                            <small class="text-muted">Estimated Payout</small>
                                        }
                                        else
                                        {
                                            <div class="fw-bold text-primary">₹ @((fd.ActualSettlementAmount ?? fd.ActualMaturityReceived ?? fd.ExpectedMaturityAmount).ToString("N2"))</div>
                                            <small class="text-muted">Settled on @(fd.ActualRedemptionDate?.ToString("dd MMM yyyy") ?? fd.MaturedAt?.ToString("dd MMM yyyy"))</small>
                                        }
                                    </td>
                                    <td>
                                        @if (fd.Status == "Active")
                                        {
                                            <span class="badge bg-success">Active</span>
                                        }
                                        else if (fd.Status.Contains("Premature"))
                                        {
                                            <span class="badge bg-warning text-dark">Redeemed (Early)</span>
                                        }
                                        else
                                        {
                                            <span class="badge bg-secondary">@fd.Status</span>
                                        }
                                    </td>
                                    <td class="text-end">
                                        <div class="d-flex align-items-center justify-content-end gap-1 flex-wrap">
                                            @if (fd.Status == "Active" && Model.IsAuthenticated)
                                            {
                                                <button type="button" class="btn btn-sm btn-outline-success py-1 px-2" data-bs-toggle="modal" data-bs-target="#redeemFDModal-@fd.Id" title="Redeem / Settle Fixed Deposit">
                                                    <i class="bi bi-cash-stack"></i> Redeem / Close
                                                </button>
                                                <button type="button" class="btn btn-sm btn-outline-primary py-1 px-2" data-bs-toggle="modal" data-bs-target="#editFDModal-@fd.Id" title="Modify Fixed Deposit">
                                                    <i class="bi bi-pencil-square"></i> Edit
                                                </button>
                                            }
                                            else if (fd.Status == "Matured" || fd.Status.Contains("Redeemed"))
                                            {
                                                <button type="button" class="btn btn-sm btn-outline-secondary py-1 px-2" data-bs-toggle="modal" data-bs-target="#redeemFDModal-@fd.Id" title="View Settlement Details">
                                                    <i class="bi bi-receipt"></i> Details
                                                </button>
                                            }

                                            @if (Model.IsAuthenticated)
                                            {
                                                <button type="button" class="btn btn-sm btn-outline-danger py-1 px-2" data-bs-toggle="modal" data-bs-target="#deleteFDModal-@fd.Id" title="Delete Fixed Deposit">
                                                    <i class="bi bi-trash"></i> Delete
                                                </button>
                                            }
                                        </div>
                                    </td>
                                </tr>
                            }
                        </tbody>
                    </table>
                </div>
            }'''

assert fd_table_target in content, "fd_table_target not found in clean_base_index.cshtml"
content = content.replace(fd_table_target, fd_table_replacement, 1)
print("1. Replaced FD table successfully.")

# ---------------------------------------------------------------------------
# 2. Update RD Card Header Actions
# ---------------------------------------------------------------------------
rd_header_target = '''                                <div class="d-flex align-items-center gap-2 flex-wrap">
                                    <span class="badge bg-primary-subtle text-primary border"><i class="bi bi-link-45deg"></i> Linked to Recurring Bills</span>
                                    <span class="badge @(rd.Status == "Active" ? "bg-success" : "bg-secondary")">@rd.Status</span>
                                    @if (Model.IsAuthenticated)
                                    {
                                        @if (rd.Status == "Active")
                                        {
                                            <button type="button" class="btn btn-sm btn-outline-primary py-1 px-2" data-bs-toggle="modal" data-bs-target="#editRDModal-@rd.Id" title="Modify Recurring Deposit">
                                                <i class="bi bi-pencil-square"></i> Edit
                                            </button>
                                        }
                                        <button type="button" class="btn btn-sm btn-outline-danger py-1 px-2" data-bs-toggle="modal" data-bs-target="#deleteRDModal-@rd.Id" title="Delete Recurring Deposit">
                                            <i class="bi bi-trash"></i> Delete
                                        </button>
                                    }
                                </div>'''

rd_header_replacement = '''                                <div class="d-flex align-items-center gap-2 flex-wrap">
                                    <span class="badge bg-info-subtle text-info border">@rd.InterestCalculationMethod @(rd.CompoundingFrequency != null ? $"({rd.CompoundingFrequency})" : "")</span>
                                    <span class="badge bg-primary-subtle text-primary border"><i class="bi bi-link-45deg"></i> Linked to Bills</span>
                                    <span class="badge @(rd.Status == "Active" ? "bg-success" : (rd.Status.Contains("Premature") || rd.Status.Contains("Closed") ? "bg-warning text-dark" : "bg-secondary"))">@rd.Status</span>
                                    @if (Model.IsAuthenticated)
                                    {
                                        @if (rd.Status == "Active")
                                        {
                                            <button type="button" class="btn btn-sm btn-outline-warning py-1 px-2" data-bs-toggle="modal" data-bs-target="#closeRDEarlyModal-@rd.Id" title="Close Recurring Deposit Early">
                                                <i class="bi bi-x-circle"></i> Close Early
                                            </button>
                                            <button type="button" class="btn btn-sm btn-outline-primary py-1 px-2" data-bs-toggle="modal" data-bs-target="#editRDModal-@rd.Id" title="Modify Recurring Deposit">
                                                <i class="bi bi-pencil-square"></i> Edit
                                            </button>
                                        }
                                        else
                                        {
                                            <button type="button" class="btn btn-sm btn-outline-secondary py-1 px-2" data-bs-toggle="modal" data-bs-target="#closeRDEarlyModal-@rd.Id" title="View Settlement Details">
                                                <i class="bi bi-receipt"></i> Details
                                            </button>
                                        }
                                        <button type="button" class="btn btn-sm btn-outline-danger py-1 px-2" data-bs-toggle="modal" data-bs-target="#deleteRDModal-@rd.Id" title="Delete Recurring Deposit">
                                            <i class="bi bi-trash"></i> Delete
                                        </button>
                                    }
                                </div>'''

assert rd_header_target in content, "rd_header_target not found in clean_base_index.cshtml"
content = content.replace(rd_header_target, rd_header_replacement, 1)
print("2. Replaced RD header actions successfully.")

# ---------------------------------------------------------------------------
# 3. Update RD Installment action cell (Pay + Skip)
# ---------------------------------------------------------------------------
rd_inst_action_target = '''                                                        <td>
                                                            @if (inst.Status != "Paid" && Model.IsAuthenticated)
                                                            {
                                                                <form asp-action="PayRDInstallment" method="post" class="d-inline">
                                                                    @Html.AntiForgeryToken()
                                                                    <input type="hidden" name="installmentId" value="@inst.Id" />
                                                                    <button type="submit" class="btn btn-xs btn-outline-success py-0 px-2"
                                                                            onclick="return confirm('Pay ₹@inst.Amount.ToString("N2") from @rd.CashAccount?.Name?');">
                                                                        Pay
                                                                    </button>
                                                                </form>
                                                            }
                                                        </td>'''

rd_inst_action_replacement = '''                                                        <td>
                                                            @if (inst.Status != "Paid" && inst.Status != "Cancelled" && Model.IsAuthenticated && rd.Status == "Active")
                                                            {
                                                                <form asp-action="PayRDInstallment" method="post" class="d-inline">
                                                                    @Html.AntiForgeryToken()
                                                                    <input type="hidden" name="installmentId" value="@inst.Id" />
                                                                    <button type="submit" class="btn btn-xs btn-outline-success py-0 px-2"
                                                                            onclick="return confirm('Pay ₹@inst.Amount.ToString("N2") from @rd.CashAccount?.Name?');">
                                                                        <i class="bi bi-check2"></i> Pay
                                                                    </button>
                                                                </form>
                                                                @if (inst.Status != "Skipped")
                                                                {
                                                                    <form asp-action="SkipRDInstallment" method="post" class="d-inline ms-1">
                                                                        @Html.AntiForgeryToken()
                                                                        <input type="hidden" name="installmentId" value="@inst.Id" />
                                                                        <button type="submit" class="btn btn-xs btn-outline-secondary py-0 px-2"
                                                                                onclick="return confirm('Skip installment #@inst.InstallmentNumber?');">
                                                                            <i class="bi bi-skip-forward"></i> Skip
                                                                        </button>
                                                                    </form>
                                                                }
                                                            }
                                                            else if (inst.Status == "Cancelled")
                                                            {
                                                                <span class="badge bg-light text-muted border">Cancelled</span>
                                                            }
                                                        </td>'''

assert rd_inst_action_target in content, "rd_inst_action_target not found in clean_base_index.cshtml"
content = content.replace(rd_inst_action_target, rd_inst_action_replacement, 1)
print("3. Replaced RD Installment action cell successfully.")

# ---------------------------------------------------------------------------
# 4. Replace newFDModal
# ---------------------------------------------------------------------------
pos_new_fd = content.find('id="newFDModal"')
pos_new_fd_start = content.rfind('<div class="modal fade"', 0, pos_new_fd)
pos_new_fd_end = content.find('    <!-- Modal: New Recurring Deposit -->', pos_new_fd_start)
assert pos_new_fd_start != -1 and pos_new_fd_end != -1, "newFDModal bounds not found"

new_fd_modal = '''    <!-- Modal: New Fixed Deposit -->
    <div class="modal fade" id="newFDModal" tabindex="-1" aria-hidden="true">
        <div class="modal-dialog modal-lg">
            <div class="modal-content">
                <form asp-action="CreateFD" method="post" id="newFdForm">
                    @Html.AntiForgeryToken()
                    <div class="modal-header">
                        <h5 class="modal-title fw-bold"><i class="bi bi-bank text-primary me-2"></i>New Fixed Deposit (FD)</h5>
                        <button type="button" class="btn-close" data-bs-dismiss="modal"></button>
                    </div>
                    <div class="modal-body">
                        <div class="row g-2 mb-3">
                            <div class="col-md-6">
                                <label class="form-label fw-semibold">Bank / Institution <span class="text-danger">*</span></label>
                                <input class="form-control" name="InstitutionName" placeholder="e.g. State Bank of India, HDFC Bank" required />
                            </div>
                            <div class="col-md-6">
                                <label class="form-label fw-semibold">FD Name / Reference <span class="text-danger">*</span></label>
                                <input class="form-control" name="Name" placeholder="e.g. 1-Year Cumulative FD" required />
                            </div>
                        </div>
                        <div class="row g-2 mb-3">
                            <div class="col-md-4">
                                <label class="form-label fw-semibold">Bank Ref / Certificate #</label>
                                <input class="form-control" name="BankReferenceNumber" placeholder="Optional certificate #" />
                            </div>
                            <div class="col-md-4">
                                <label class="form-label fw-semibold">Principal (₹) <span class="text-danger">*</span></label>
                                <input class="form-control" type="number" step="0.01" min="0.01" id="newFdPrincipal" name="PrincipalAmount" placeholder="e.g. 50000" oninput="recalcNewFdEstimate()" required />
                            </div>
                            <div class="col-md-4">
                                <label class="form-label fw-semibold">Annual Interest Rate (% p.a.) <span class="text-danger">*</span></label>
                                <input class="form-control" type="number" step="0.01" min="0" max="100" id="newFdRate" name="AnnualInterestRate" value="7.10" oninput="recalcNewFdEstimate()" required />
                            </div>
                        </div>
                        <div class="row g-2 mb-3">
                            <div class="col-md-6">
                                <label class="form-label fw-semibold">Opening Date <span class="text-danger">*</span></label>
                                <input class="form-control" type="date" id="newFdOpeningDate" name="OpeningDate" value="@DateTime.Today.ToString("yyyy-MM-dd")" onchange="recalcNewFdEstimate()" required />
                            </div>
                            <div class="col-md-6">
                                <label class="form-label fw-semibold">Contractual Maturity Date <span class="text-danger">*</span></label>
                                <input class="form-control" type="date" id="newFdMaturityDate" name="MaturityDate" value="@DateTime.Today.AddYears(1).ToString("yyyy-MM-dd")" onchange="recalcNewFdEstimate()" required />
                            </div>
                        </div>
                        <div class="row g-2 mb-3">
                            <div class="col-md-6">
                                <label class="form-label fw-semibold">Interest Calculation Method <span class="text-danger">*</span></label>
                                <select class="form-select" id="newFdMethod" name="InterestCalculationMethod" onchange="handleFdMethodChange('newFd')">
                                    <option value="Compound" selected>Compound Interest</option>
                                    <option value="Simple">Simple Interest</option>
                                </select>
                            </div>
                            <div class="col-md-6" id="newFdCompoundingWrapper">
                                <label class="form-label fw-semibold">Compounding Frequency <span class="text-danger">*</span></label>
                                <select class="form-select" id="newFdCompoundingFreq" name="CompoundingFrequency" onchange="recalcNewFdEstimate()">
                                    <option value="Quarterly" selected>Quarterly (Indian Banking Standard)</option>
                                    <option value="Monthly">Monthly</option>
                                    <option value="Half-Yearly">Half-Yearly</option>
                                    <option value="Annually">Annually</option>
                                </select>
                                <small class="text-muted">Applicable only for compound interest.</small>
                            </div>
                        </div>
                        <div class="row g-2 mb-3">
                            <div class="col-md-6">
                                <label class="form-label fw-semibold">Interest Payout Frequency <span class="text-danger">*</span></label>
                                <select class="form-select" id="newFdPayoutFreq" name="InterestPayoutFrequency" onchange="recalcNewFdEstimate()">
                                    <option value="At maturity" selected>At maturity (Reinvested / Cumulative)</option>
                                    <option value="Monthly payout">Monthly payout</option>
                                    <option value="Quarterly payout">Quarterly payout</option>
                                    <option value="Half-yearly payout">Half-yearly payout</option>
                                    <option value="Yearly payout">Yearly payout</option>
                                </select>
                                <small class="text-muted">Paid-out interest is not added to principal.</small>
                            </div>
                            <div class="col-md-6">
                                <label class="form-label fw-semibold">Premature Closure Penalty (% p.a.)</label>
                                <input class="form-control" type="number" step="0.01" min="0" max="20" name="PrematurePenaltyRate" value="1.00" />
                                <small class="text-muted">Standard bank premature penalty rate reduction.</small>
                            </div>
                        </div>

                        <!-- Live Calculation Preview Card -->
                        <div class="card bg-light border p-3 mb-3">
                            <div class="d-flex justify-content-between align-items-center mb-1">
                                <span class="fw-semibold text-secondary"><i class="bi bi-calculator me-1"></i> Authoritative Backend Calculation Estimate</span>
                                <span class="badge bg-secondary-subtle text-secondary border" id="newFdPreviewBadge">Compound · Quarterly</span>
                            </div>
                            <div class="row g-2 text-center mt-1">
                                <div class="col-4 border-end">
                                    <small class="text-muted d-block">Principal</small>
                                    <strong class="fs-6" id="newFdPreviewPrincipal">₹ 0.00</strong>
                                </div>
                                <div class="col-4 border-end">
                                    <small class="text-muted d-block">Estimated Interest</small>
                                    <strong class="fs-6 text-success" id="newFdPreviewInterest">₹ 0.00</strong>
                                </div>
                                <div class="col-4">
                                    <small class="text-muted d-block">Maturity Amount</small>
                                    <strong class="fs-6 text-dark" id="newFdPreviewMaturity">₹ 0.00</strong>
                                </div>
                            </div>
                            <div class="mt-2 text-muted" style="font-size: 0.8rem;" id="newFdPreviewPayoutDesc">
                                Lump sum compounding reinvestment paid at contractual maturity.
                            </div>
                        </div>

                        <div class="mb-3">
                            <label class="form-label fw-semibold">Bank-Provided Maturity Amount (Optional Manual Override)</label>
                            <input class="form-control" type="number" step="0.01" min="0" name="ManualMaturityAmount" placeholder="Leave empty to use authoritative estimate" />
                            <small class="text-muted">Provide if your bank document specifies an exact maturity figure.</small>
                        </div>
                        <div class="mb-3">
                            <label class="form-label fw-semibold">Fund From Cash/Bank Account <span class="text-danger">*</span></label>
                            <select class="form-select" name="CashAccountId" required>
                                <option value="">-- Choose Account to Debit --</option>
                                @foreach (var acc in Model.AvailableAccounts)
                                {
                                    <option value="@acc.Id">@acc.Name (@acc.AccountType)</option>
                                }
                            </select>
                        </div>
                        <div class="mb-3">
                            <label class="form-label fw-semibold">Notes / Remarks</label>
                            <textarea class="form-control" name="Notes" rows="2" placeholder="Certificate #, renewal instructions, etc."></textarea>
                        </div>
                    </div>
                    <div class="modal-footer">
                        <button type="button" class="btn btn-secondary" data-bs-dismiss="modal">Cancel</button>
                        <button type="submit" class="btn btn-primary"><i class="bi bi-check-lg"></i> Open Fixed Deposit</button>
                    </div>
                </form>
            </div>
        </div>
    </div>
'''

content = content[:pos_new_fd_start] + new_fd_modal + content[pos_new_fd_end:]
print("4. Replaced newFDModal successfully.")

# ---------------------------------------------------------------------------
# 5. Replace newRDModal
# ---------------------------------------------------------------------------
pos_new_rd = content.find('id="newRDModal"')
pos_new_rd_start = content.rfind('<div class="modal fade"', 0, pos_new_rd)
pos_new_rd_end = content.find('<!-- Modal: New Stock Investment', pos_new_rd_start)
assert pos_new_rd_start != -1 and pos_new_rd_end != -1, "newRDModal bounds not found"

new_rd_modal = '''    <!-- Modal: New Recurring Deposit -->
    <div class="modal fade" id="newRDModal" tabindex="-1" aria-hidden="true">
        <div class="modal-dialog modal-lg">
            <div class="modal-content">
                <form asp-action="CreateRD" method="post" id="newRdForm">
                    @Html.AntiForgeryToken()
                    <div class="modal-header">
                        <h5 class="modal-title fw-bold"><i class="bi bi-arrow-repeat text-info me-2"></i>New Recurring Deposit (RD)</h5>
                        <button type="button" class="btn-close" data-bs-dismiss="modal"></button>
                    </div>
                    <div class="modal-body">
                        <div class="row g-2 mb-3">
                            <div class="col-md-6">
                                <label class="form-label fw-semibold">Bank / Institution <span class="text-danger">*</span></label>
                                <input class="form-control" name="InstitutionName" placeholder="e.g. ICICI Bank, SBI" required />
                            </div>
                            <div class="col-md-6">
                                <label class="form-label fw-semibold">RD Name / Scheme <span class="text-danger">*</span></label>
                                <input class="form-control" name="Name" placeholder="e.g. Higher Education Savings RD" required />
                            </div>
                        </div>
                        <div class="row g-2 mb-3">
                            <div class="col-md-4">
                                <label class="form-label fw-semibold">Bank Ref / Account #</label>
                                <input class="form-control" name="BankReferenceNumber" placeholder="Optional bank RD ref #" />
                            </div>
                            <div class="col-md-4">
                                <label class="form-label fw-semibold">Monthly Installment (₹) <span class="text-danger">*</span></label>
                                <input class="form-control" type="number" step="0.01" min="1" id="newRdAmount" name="MonthlyInstallmentAmount" placeholder="e.g. 5000" oninput="recalcNewRdEstimate()" required />
                            </div>
                            <div class="col-md-4">
                                <label class="form-label fw-semibold">Annual Interest Rate (% p.a.) <span class="text-danger">*</span></label>
                                <input class="form-control" type="number" step="0.01" min="0" max="100" id="newRdRate" name="AnnualInterestRate" value="7.00" oninput="recalcNewRdEstimate()" required />
                            </div>
                        </div>
                        <div class="row g-2 mb-3">
                            <div class="col-md-4">
                                <label class="form-label fw-semibold">Opening Date <span class="text-danger">*</span></label>
                                <input class="form-control" type="date" id="newRdOpeningDate" name="OpeningDate" value="@DateTime.Today.ToString("yyyy-MM-dd")" onchange="recalcNewRdEstimate()" required />
                            </div>
                            <div class="col-md-4">
                                <label class="form-label fw-semibold">Monthly Payment Day (1-31) <span class="text-danger">*</span></label>
                                <input class="form-control" type="number" min="1" max="31" id="newRdDay" name="InstallmentDay" value="@DateTime.Today.Day" required />
                            </div>
                            <div class="col-md-4">
                                <label class="form-label fw-semibold">Total Tenure (Months) <span class="text-danger">*</span></label>
                                <input class="form-control" type="number" min="1" max="360" id="newRdTenure" name="TotalMonths" value="12" oninput="recalcNewRdEstimate()" required />
                            </div>
                        </div>
                        <div class="row g-2 mb-3">
                            <div class="col-md-6">
                                <label class="form-label fw-semibold">Interest Calculation Method <span class="text-danger">*</span></label>
                                <select class="form-select" id="newRdMethod" name="InterestCalculationMethod" onchange="handleRdMethodChange('newRd')">
                                    <option value="Compound" selected>Compound Interest</option>
                                    <option value="Simple">Simple Interest</option>
                                </select>
                            </div>
                            <div class="col-md-6" id="newRdCompoundingWrapper">
                                <label class="form-label fw-semibold">Compounding Frequency <span class="text-danger">*</span></label>
                                <select class="form-select" id="newRdCompoundingFreq" name="CompoundingFrequency" onchange="recalcNewRdEstimate()">
                                    <option value="Quarterly" selected>Quarterly (Indian Banking Standard)</option>
                                    <option value="Monthly">Monthly</option>
                                    <option value="Half-Yearly">Half-Yearly</option>
                                    <option value="Annually">Annually</option>
                                </select>
                                <small class="text-muted">Applicable only for compound interest.</small>
                            </div>
                        </div>
                        <div class="row g-2 mb-3">
                            <div class="col-md-6">
                                <label class="form-label fw-semibold">Interest Payout Convention <span class="text-danger">*</span></label>
                                <select class="form-select" name="InterestPayoutConvention">
                                    <option value="At maturity" selected>At maturity (Reinvested until completion)</option>
                                    <option value="Periodic">Periodic</option>
                                </select>
                            </div>
                            <div class="col-md-6">
                                <label class="form-label fw-semibold">Premature Closure Penalty (% p.a.)</label>
                                <input class="form-control" type="number" step="0.01" min="0" max="20" name="PrematurePenaltyRate" value="1.00" />
                                <small class="text-muted">Standard penalty deduction rate if closed before tenure.</small>
                            </div>
                        </div>

                        <!-- Live Calculation Preview Card -->
                        <div class="card bg-light border p-3 mb-3">
                            <div class="d-flex justify-content-between align-items-center mb-1">
                                <span class="fw-semibold text-secondary"><i class="bi bi-calculator me-1"></i> Authoritative Backend Calculation Estimate</span>
                                <span class="badge bg-secondary-subtle text-secondary border" id="newRdPreviewBadge">Compound · Quarterly</span>
                            </div>
                            <div class="row g-2 text-center mt-1">
                                <div class="col-4 border-end">
                                    <small class="text-muted d-block">Total Deposit</small>
                                    <strong class="fs-6" id="newRdPreviewPrincipal">₹ 0.00</strong>
                                </div>
                                <div class="col-4 border-end">
                                    <small class="text-muted d-block">Estimated Interest</small>
                                    <strong class="fs-6 text-success" id="newRdPreviewInterest">₹ 0.00</strong>
                                </div>
                                <div class="col-4">
                                    <small class="text-muted d-block">Maturity Amount</small>
                                    <strong class="fs-6 text-dark" id="newRdPreviewMaturity">₹ 0.00</strong>
                                </div>
                            </div>
                            <div class="mt-2 text-muted" style="font-size: 0.8rem;" id="newRdPreviewDateDesc">
                                Estimated completion based on selected tenure.
                            </div>
                        </div>

                        <div class="mb-3">
                            <label class="form-label fw-semibold">Bank-Provided Maturity Amount (Optional Manual Override)</label>
                            <input class="form-control" type="number" step="0.01" min="0" name="ManualMaturityAmount" placeholder="Leave empty to use authoritative estimate" />
                            <small class="text-muted">Provide if your bank advice specifies an exact maturity figure.</small>
                        </div>
                        <div class="mb-3">
                            <label class="form-label fw-semibold">Funding Cash / Bank Account <span class="text-danger">*</span></label>
                            <select class="form-select" name="CashAccountId" required>
                                <option value="">-- Choose Account to Fund Installments --</option>
                                @foreach (var acc in Model.AvailableAccounts)
                                {
                                    <option value="@acc.Id">@acc.Name (@acc.AccountType)</option>
                                }
                            </select>
                            <small class="text-muted">Each monthly installment will be debited from this account when you pay.</small>
                        </div>
                    </div>
                    <div class="modal-footer">
                        <button type="button" class="btn btn-secondary" data-bs-dismiss="modal">Cancel</button>
                        <button type="submit" class="btn btn-info text-white"><i class="bi bi-check-lg"></i> Create Recurring Deposit</button>
                    </div>
                </form>
            </div>
        </div>
    </div>
'''

content = content[:pos_new_rd_start] + new_rd_modal + content[pos_new_rd_end:]
print("5. Replaced newRDModal successfully.")

# ---------------------------------------------------------------------------
# 6. Add dedicated #redeemFDModal-@fd.Id into FixedDeposits loop
# ---------------------------------------------------------------------------
# Find where editFDModal is inside @foreach (var fd in Model.FixedDeposits)
pos_fd_loop = content.find('<!-- Modals: Edit & Delete for Fixed Deposits -->')
pos_fd_foreach = content.find('@foreach (var fd in Model.FixedDeposits)', pos_fd_loop)
pos_edit_fd = content.find('id="editFDModal-@fd.Id"', pos_fd_foreach)
pos_edit_fd_modal_start = content.rfind('<div class="modal fade"', pos_fd_foreach, pos_edit_fd)

redeem_fd_modal = '''        <!-- Dedicated Redeem / Close FD Modal -->
        <div class="modal fade" id="redeemFDModal-@fd.Id" tabindex="-1" aria-hidden="true">
            <div class="modal-dialog modal-lg">
                <div class="modal-content">
                    <form asp-action="RedeemFD" method="post">
                        @Html.AntiForgeryToken()
                        <input type="hidden" name="Id" value="@fd.Id" />
                        <div class="modal-header bg-success text-white">
                            <h5 class="modal-title fw-bold"><i class="bi bi-cash-coin me-2"></i>Redeem / Settle Fixed Deposit: @fd.Name</h5>
                            <button type="button" class="btn-close btn-close-white" data-bs-dismiss="modal"></button>
                        </div>
                        <div class="modal-body">
                            <!-- Contractual Summary Info -->
                            <div class="card bg-light border p-3 mb-3">
                                <div class="row g-2">
                                    <div class="col-6 col-md-3">
                                        <small class="text-muted d-block">Original Principal</small>
                                        <strong class="fs-6">₹ @fd.PrincipalAmount.ToString("N2")</strong>
                                    </div>
                                    <div class="col-6 col-md-3">
                                        <small class="text-muted d-block">Annual Interest Rate</small>
                                        <strong class="fs-6 text-info">@fd.AnnualInterestRate% p.a.</strong>
                                    </div>
                                    <div class="col-6 col-md-3">
                                        <small class="text-muted d-block">Contractual Maturity</small>
                                        <strong class="fs-6">@fd.MaturityDate.ToString("dd MMM yyyy")</strong>
                                    </div>
                                    <div class="col-6 col-md-3">
                                        <small class="text-muted d-block">Method & Compounding</small>
                                        <span class="badge bg-light text-dark border">@fd.InterestCalculationMethod @(fd.CompoundingFrequency != null ? $"({fd.CompoundingFrequency})" : "")</span>
                                    </div>
                                </div>
                            </div>

                            @if (DateTime.Today < fd.MaturityDate)
                            {
                                <div class="alert alert-warning py-2 mb-3">
                                    <i class="bi bi-exclamation-triangle-fill me-1"></i> <strong>Premature Redemption:</strong> You are redeeming before contractual maturity (@fd.MaturityDate.ToString("dd MMM yyyy")). Pro-rata holding period interest will apply with a premature penalty rate of @(fd.PrematurePenaltyRate ?? 1.0m)% p.a. If the bank's exact penalty rule is unknown, you can enter the bank-confirmed settlement amount below.
                                </div>
                            }

                            <div class="row g-2 mb-3">
                                <div class="col-md-6">
                                    <label class="form-label fw-semibold">Actual Redemption Date <span class="text-danger">*</span></label>
                                    <input class="form-control" type="date" name="ActualRedemptionDate" id="fdRedeemDate-@fd.Id" value="@DateTime.Today.ToString("yyyy-MM-dd")" min="@fd.OpeningDate.ToString("yyyy-MM-dd")" onchange="recalcFdRedeemModal(@fd.Id, @fd.PrincipalAmount, @fd.AnnualInterestRate, '@fd.OpeningDate.ToString("yyyy-MM-dd")', '@fd.MaturityDate.ToString("yyyy-MM-dd")', '@fd.InterestCalculationMethod', '@(fd.CompoundingFrequency ?? "")', '@fd.InterestPayoutFrequency', @(fd.PrematurePenaltyRate ?? 1.0m), @fd.InterestPaidPreviously)" required />
                                </div>
                                <div class="col-md-6">
                                    <label class="form-label fw-semibold">Credit Proceeds To Account <span class="text-danger">*</span></label>
                                    <select class="form-select" name="ReceivingCashAccountId" required>
                                        @foreach (var acc in Model.AvailableAccounts)
                                        {
                                            <option value="@acc.Id" selected="@(acc.Id == fd.CashAccountId)">@acc.Name (@acc.AccountType)</option>
                                        }
                                    </select>
                                </div>
                            </div>

                            <div class="row g-2 mb-3">
                                <div class="col-md-4">
                                    <label class="form-label fw-semibold">Bank-Confirmed Settlement Amount (₹)</label>
                                    <input class="form-control" type="number" step="0.01" min="0" name="ActualSettlementAmount" id="fdActualSettlement-@fd.Id" placeholder="Optional manual override" oninput="recalcFdRedeemModal(@fd.Id, @fd.PrincipalAmount, @fd.AnnualInterestRate, '@fd.OpeningDate.ToString("yyyy-MM-dd")', '@fd.MaturityDate.ToString("yyyy-MM-dd")', '@fd.InterestCalculationMethod', '@(fd.CompoundingFrequency ?? "")', '@fd.InterestPayoutFrequency', @(fd.PrematurePenaltyRate ?? 1.0m), @fd.InterestPaidPreviously)" />
                                    <small class="text-muted">Enter if bank confirmed final payout.</small>
                                </div>
                                <div class="col-md-4">
                                    <label class="form-label fw-semibold">Premature Penalty Deducted (₹)</label>
                                    <input class="form-control" type="number" step="0.01" min="0" name="ManualPenalty" id="fdPenalty-@fd.Id" placeholder="e.g. 0.00" oninput="recalcFdRedeemModal(@fd.Id, @fd.PrincipalAmount, @fd.AnnualInterestRate, '@fd.OpeningDate.ToString("yyyy-MM-dd")', '@fd.MaturityDate.ToString("yyyy-MM-dd")', '@fd.InterestCalculationMethod', '@(fd.CompoundingFrequency ?? "")', '@fd.InterestPayoutFrequency', @(fd.PrematurePenaltyRate ?? 1.0m), @fd.InterestPaidPreviously)" />
                                </div>
                                <div class="col-md-4">
                                    <label class="form-label fw-semibold">Tax / TDS Deducted (₹)</label>
                                    <input class="form-control" type="number" step="0.01" min="0" name="ManualTds" id="fdTds-@fd.Id" placeholder="e.g. 0.00" oninput="recalcFdRedeemModal(@fd.Id, @fd.PrincipalAmount, @fd.AnnualInterestRate, '@fd.OpeningDate.ToString("yyyy-MM-dd")', '@fd.MaturityDate.ToString("yyyy-MM-dd")', '@fd.InterestCalculationMethod', '@(fd.CompoundingFrequency ?? "")', '@fd.InterestPayoutFrequency', @(fd.PrematurePenaltyRate ?? 1.0m), @fd.InterestPaidPreviously)" />
                                </div>
                            </div>

                            <!-- Live Settlement Estimate Box -->
                            <div class="card bg-success-subtle border-success p-3 mb-3">
                                <div class="d-flex justify-content-between align-items-center mb-1">
                                    <span class="fw-semibold text-success"><i class="bi bi-wallet2 me-1"></i> Net Settlement Credit Preview</span>
                                    <span class="badge bg-light text-dark border" id="fdPreviewStatusBadge-@fd.Id">@(DateTime.Today < fd.MaturityDate ? "Premature Redemption" : "Full Maturity Settlement")</span>
                                </div>
                                <div class="row g-2 text-center mt-1">
                                    <div class="col-4 border-end">
                                        <small class="text-muted d-block">Principal Returned</small>
                                        <strong class="fs-6" id="fdPreviewReturnedPrincipal-@fd.Id">₹ @fd.PrincipalAmount.ToString("N2")</strong>
                                    </div>
                                    <div class="col-4 border-end">
                                        <small class="text-muted d-block">Interest Earned</small>
                                        <strong class="fs-6 text-success" id="fdPreviewInterest-@fd.Id">₹ 0.00</strong>
                                    </div>
                                    <div class="col-4">
                                        <small class="text-muted d-block">Net Cash Credited</small>
                                        <strong class="fs-5 text-dark" id="fdPreviewNetSettlement-@fd.Id">₹ @fd.PrincipalAmount.ToString("N2")</strong>
                                    </div>
                                </div>
                            </div>

                            <div class="mb-3">
                                <label class="form-label fw-semibold">Settlement Remarks / Reference #</label>
                                <textarea class="form-control" name="Notes" rows="2" placeholder="Bank advice #, settlement reference, etc."></textarea>
                            </div>
                        </div>
                        <div class="modal-footer">
                            <button type="button" class="btn btn-secondary" data-bs-dismiss="modal">Cancel</button>
                            <button type="submit" class="btn btn-success"><i class="bi bi-check2-circle me-1"></i> Confirm Settlement & Credit Account</button>
                        </div>
                    </form>
                </div>
            </div>
        </div>
'''

content = content[:pos_edit_fd_modal_start] + redeem_fd_modal + content[pos_edit_fd_modal_start:]
print("6. Inserted redeemFDModal into FixedDeposits loop successfully.")

# ---------------------------------------------------------------------------
# 7. Add dedicated #closeRDEarlyModal-@rd.Id into RecurringDeposits loop
# ---------------------------------------------------------------------------
pos_rd_loop = content.find('<!-- Modals: Edit & Delete for Recurring Deposits -->')
pos_rd_foreach = content.find('@foreach (var rd in Model.RecurringDeposits)', pos_rd_loop)
pos_edit_rd = content.find('id="editRDModal-@rd.Id"', pos_rd_foreach)
pos_edit_rd_modal_start = content.rfind('<div class="modal fade"', pos_rd_foreach, pos_edit_rd)

close_rd_modal = '''        <!-- Dedicated Close RD Early Modal -->
        <div class="modal fade" id="closeRDEarlyModal-@rd.Id" tabindex="-1" aria-hidden="true">
            <div class="modal-dialog modal-lg">
                <div class="modal-content">
                    <form asp-action="CloseRDEarly" method="post">
                        @Html.AntiForgeryToken()
                        <input type="hidden" name="Id" value="@rd.Id" />
                        <div class="modal-header bg-warning text-dark">
                            <h5 class="modal-title fw-bold"><i class="bi bi-x-circle me-2"></i>Close Recurring Deposit Early: @rd.Name</h5>
                            <button type="button" class="btn-close" data-bs-dismiss="modal"></button>
                        </div>
                        <div class="modal-body">
                            <div class="card bg-light border p-3 mb-3">
                                <div class="row g-2">
                                    <div class="col-6 col-md-3">
                                        <small class="text-muted d-block">Principal Deposited</small>
                                        <strong class="fs-6 text-primary">₹ @rd.TotalPrincipalPaid.ToString("N2")</strong>
                                    </div>
                                    <div class="col-6 col-md-3">
                                        <small class="text-muted d-block">Paid Installments</small>
                                        <strong class="fs-6">@rd.PaidInstallmentsCount / @rd.TotalExpectedInstallments</strong>
                                    </div>
                                    <div class="col-6 col-md-3">
                                        <small class="text-muted d-block">Contractual Maturity</small>
                                        <strong class="fs-6">@rd.MaturityDate.ToString("dd MMM yyyy")</strong>
                                    </div>
                                    <div class="col-6 col-md-3">
                                        <small class="text-muted d-block">Annual Interest Rate</small>
                                        <strong class="fs-6 text-info">@rd.AnnualInterestRate% p.a.</strong>
                                    </div>
                                </div>
                            </div>

                            <div class="alert alert-warning py-2 mb-3">
                                <i class="bi bi-exclamation-triangle-fill me-1"></i> <strong>Premature Closure Policy:</strong> Unpaid future installments will NOT be counted as principal and will not earn interest. Only installments actually paid up to closure date earn pro-rata interest minus applicable penalty. All remaining scheduled installments will be cancelled.
                            </div>

                            <div class="row g-2 mb-3">
                                <div class="col-md-6">
                                    <label class="form-label fw-semibold">Actual Closure Date <span class="text-danger">*</span></label>
                                    <input class="form-control" type="date" name="ActualClosureDate" id="rdClosureDate-@rd.Id" value="@DateTime.Today.ToString("yyyy-MM-dd")" min="@rd.OpeningDate.ToString("yyyy-MM-dd")" onchange="recalcRdClosureModal(@rd.Id, @rd.TotalPrincipalPaid, @rd.PaidInstallmentsCount, @rd.TotalExpectedInstallments, @(rd.AnnualInterestRate ?? 0), '@rd.OpeningDate.ToString("yyyy-MM-dd")', '@rd.MaturityDate.ToString("yyyy-MM-dd")', @(rd.PrematurePenaltyRate ?? 1.0m), @rd.InterestPaidPreviously)" required />
                                </div>
                                <div class="col-md-6">
                                    <label class="form-label fw-semibold">Credit Proceeds To Account <span class="text-danger">*</span></label>
                                    <select class="form-select" name="ReceivingCashAccountId" required>
                                        @foreach (var acc in Model.AvailableAccounts)
                                        {
                                            <option value="@acc.Id" selected="@(acc.Id == rd.CashAccountId)">@acc.Name (@acc.AccountType)</option>
                                        }
                                    </select>
                                </div>
                            </div>

                            <div class="row g-2 mb-3">
                                <div class="col-md-4">
                                    <label class="form-label fw-semibold">Bank-Confirmed Settlement Amount (₹)</label>
                                    <input class="form-control" type="number" step="0.01" min="0" name="ActualSettlementAmount" id="rdActualSettlement-@rd.Id" placeholder="Optional manual override" oninput="recalcRdClosureModal(@rd.Id, @rd.TotalPrincipalPaid, @rd.PaidInstallmentsCount, @rd.TotalExpectedInstallments, @(rd.AnnualInterestRate ?? 0), '@rd.OpeningDate.ToString("yyyy-MM-dd")', '@rd.MaturityDate.ToString("yyyy-MM-dd")', @(rd.PrematurePenaltyRate ?? 1.0m), @rd.InterestPaidPreviously)" />
                                    <small class="text-muted">Enter if bank gave exact closure amount.</small>
                                </div>
                                <div class="col-md-4">
                                    <label class="form-label fw-semibold">Premature Penalty Deducted (₹)</label>
                                    <input class="form-control" type="number" step="0.01" min="0" name="ManualPenalty" id="rdPenalty-@rd.Id" placeholder="e.g. 0.00" oninput="recalcRdClosureModal(@rd.Id, @rd.TotalPrincipalPaid, @rd.PaidInstallmentsCount, @rd.TotalExpectedInstallments, @(rd.AnnualInterestRate ?? 0), '@rd.OpeningDate.ToString("yyyy-MM-dd")', '@rd.MaturityDate.ToString("yyyy-MM-dd")', @(rd.PrematurePenaltyRate ?? 1.0m), @rd.InterestPaidPreviously)" />
                                </div>
                                <div class="col-md-4">
                                    <label class="form-label fw-semibold">Tax / TDS Deducted (₹)</label>
                                    <input class="form-control" type="number" step="0.01" min="0" name="ManualTds" id="rdTds-@rd.Id" placeholder="e.g. 0.00" oninput="recalcRdClosureModal(@rd.Id, @rd.TotalPrincipalPaid, @rd.PaidInstallmentsCount, @rd.TotalExpectedInstallments, @(rd.AnnualInterestRate ?? 0), '@rd.OpeningDate.ToString("yyyy-MM-dd")', '@rd.MaturityDate.ToString("yyyy-MM-dd")', @(rd.PrematurePenaltyRate ?? 1.0m), @rd.InterestPaidPreviously)" />
                                </div>
                            </div>

                            <!-- Live RD Early Settlement Preview Box -->
                            <div class="card bg-warning-subtle border-warning p-3 mb-3">
                                <div class="d-flex justify-content-between align-items-center mb-1">
                                    <span class="fw-semibold text-dark"><i class="bi bi-wallet2 me-1"></i> Net RD Settlement Credit Preview</span>
                                    <span class="badge bg-light text-dark border">Early Closure</span>
                                </div>
                                <div class="row g-2 text-center mt-1">
                                    <div class="col-4 border-end">
                                        <small class="text-muted d-block">Principal Deposited</small>
                                        <strong class="fs-6" id="rdPreviewReturnedPrincipal-@rd.Id">₹ @rd.TotalPrincipalPaid.ToString("N2")</strong>
                                    </div>
                                    <div class="col-4 border-end">
                                        <small class="text-muted d-block">Interest Earned</small>
                                        <strong class="fs-6 text-success" id="rdPreviewInterest-@rd.Id">₹ 0.00</strong>
                                    </div>
                                    <div class="col-4">
                                        <small class="text-muted d-block">Net Cash Credited</small>
                                        <strong class="fs-5 text-dark" id="rdPreviewNetSettlement-@rd.Id">₹ @rd.TotalPrincipalPaid.ToString("N2")</strong>
                                    </div>
                                </div>
                            </div>

                            <div class="mb-3">
                                <label class="form-label fw-semibold">Closure Remarks / Reference #</label>
                                <textarea class="form-control" name="Notes" rows="2" placeholder="Bank closure advice #, reason, etc."></textarea>
                            </div>
                        </div>
                        <div class="modal-footer">
                            <button type="button" class="btn btn-secondary" data-bs-dismiss="modal">Cancel</button>
                            <button type="submit" class="btn btn-warning"><i class="bi bi-check2-circle me-1"></i> Confirm Early Closure & Credit Account</button>
                        </div>
                    </form>
                </div>
            </div>
        </div>
'''

content = content[:pos_edit_rd_modal_start] + close_rd_modal + content[pos_edit_rd_modal_start:]
print("7. Inserted closeRDEarlyModal into RecurringDeposits loop successfully.")

# ---------------------------------------------------------------------------
# 8. Add JavaScript helpers into <script> section at end of file
# ---------------------------------------------------------------------------
pos_script_end = content.rfind('</script>')
assert pos_script_end != -1, "</script> tag not found"

js_helpers = '''
    // =========================================================================
    // FD & RD Live Calculation and Dynamic Form Handlers
    // =========================================================================
    function handleFdMethodChange(prefix) {
        var methodEl = document.getElementById(prefix + 'Method');
        var wrapperEl = document.getElementById(prefix + 'CompoundingWrapper');
        if (!methodEl || !wrapperEl) return;

        if (methodEl.value === 'Simple') {
            wrapperEl.style.display = 'none';
        } else {
            wrapperEl.style.display = 'block';
        }
        recalcNewFdEstimate();
    }

    function recalcNewFdEstimate() {
        var principal = parseFloat(document.getElementById('newFdPrincipal')?.value) || 0;
        var rate = parseFloat(document.getElementById('newFdRate')?.value) || 0;
        var openDateStr = document.getElementById('newFdOpeningDate')?.value;
        var matDateStr = document.getElementById('newFdMaturityDate')?.value;
        var method = document.getElementById('newFdMethod')?.value || 'Compound';
        var compFreq = document.getElementById('newFdCompoundingFreq')?.value || 'Quarterly';
        var payoutFreq = document.getElementById('newFdPayoutFreq')?.value || 'At maturity';

        var pBadge = document.getElementById('newFdPreviewBadge');
        var pPrincipal = document.getElementById('newFdPreviewPrincipal');
        var pInterest = document.getElementById('newFdPreviewInterest');
        var pMaturity = document.getElementById('newFdPreviewMaturity');
        var pDesc = document.getElementById('newFdPreviewPayoutDesc');

        if (!openDateStr || !matDateStr || principal <= 0 || rate < 0) {
            if (pPrincipal) pPrincipal.innerText = '₹ ' + principal.toFixed(2);
            if (pInterest) pInterest.innerText = '₹ 0.00';
            if (pMaturity) pMaturity.innerText = '₹ ' + principal.toFixed(2);
            return;
        }

        var d1 = new Date(openDateStr);
        var d2 = new Date(matDateStr);
        var days = Math.max(0, (d2 - d1) / (1000 * 60 * 60 * 24));
        var t = days / 365.25;

        var interest = 0;
        var maturity = principal;

        if (method === 'Simple') {
            interest = principal * (rate / 100) * t;
            maturity = principal + interest;
            if (pBadge) pBadge.innerText = 'Simple Interest (' + payoutFreq + ')';
            if (pDesc) pDesc.innerText = 'Simple interest calculated on ₹' + principal.toFixed(2) + ' over ' + Math.round(days) + ' days.';
        } else {
            var n = 4;
            if (compFreq === 'Monthly') n = 12;
            else if (compFreq === 'Quarterly') n = 4;
            else if (compFreq === 'Half-Yearly') n = 2;
            else if (compFreq === 'Annually') n = 1;

            if (payoutFreq === 'At maturity') {
                maturity = principal * Math.pow(1 + (rate / 100) / n, n * t);
                interest = maturity - principal;
                if (pBadge) pBadge.innerText = 'Compound · ' + compFreq;
                if (pDesc) pDesc.innerText = 'Compounded ' + compFreq.toLowerCase() + ' and reinvested until contractual maturity.';
            } else {
                interest = principal * (rate / 100) * t;
                maturity = principal + interest;
                if (pBadge) pBadge.innerText = 'Periodic Payout (' + payoutFreq + ')';
                if (pDesc) pDesc.innerText = 'Interest disbursed periodically; principal returned at maturity.';
            }
        }

        interest = Math.max(0, Math.round(interest * 100) / 100);
        maturity = Math.max(principal, Math.round(maturity * 100) / 100);

        if (pPrincipal) pPrincipal.innerText = '₹ ' + principal.toLocaleString('en-IN', { minimumFractionDigits: 2, maximumFractionDigits: 2 });
        if (pInterest) pInterest.innerText = '₹ ' + interest.toLocaleString('en-IN', { minimumFractionDigits: 2, maximumFractionDigits: 2 });
        if (pMaturity) pMaturity.innerText = '₹ ' + maturity.toLocaleString('en-IN', { minimumFractionDigits: 2, maximumFractionDigits: 2 });
    }

    function recalcFdRedeemModal(fdId, principal, annualRate, openingDateStr, maturityDateStr, method, compFreq, payoutFreq, penaltyRate, interestPaidPreviously) {
        var redeemDateStr = document.getElementById('fdRedeemDate-' + fdId)?.value;
        var actualOverride = parseFloat(document.getElementById('fdActualSettlement-' + fdId)?.value);
        var manualPenalty = parseFloat(document.getElementById('fdPenalty-' + fdId)?.value) || 0;
        var manualTds = parseFloat(document.getElementById('fdTds-' + fdId)?.value) || 0;

        var badgeEl = document.getElementById('fdPreviewStatusBadge-' + fdId);
        var retPrincipalEl = document.getElementById('fdPreviewReturnedPrincipal-' + fdId);
        var interestEl = document.getElementById('fdPreviewInterest-' + fdId);
        var netSettlementEl = document.getElementById('fdPreviewNetSettlement-' + fdId);

        if (!redeemDateStr) return;

        var dOpen = new Date(openingDateStr);
        var dMat = new Date(maturityDateStr);
        var dRedeem = new Date(redeemDateStr);

        var isPremature = dRedeem < dMat;
        if (badgeEl) {
            badgeEl.innerText = isPremature ? 'Premature Redemption' : 'Full Maturity Settlement';
            badgeEl.className = 'badge border ' + (isPremature ? 'bg-warning text-dark' : 'bg-success text-white');
        }

        if (!isNaN(actualOverride) && actualOverride > 0) {
            var interestPart = Math.max(0, actualOverride - principal);
            if (retPrincipalEl) retPrincipalEl.innerText = '₹ ' + Math.min(principal, actualOverride).toLocaleString('en-IN', { minimumFractionDigits: 2, maximumFractionDigits: 2 });
            if (interestEl) interestEl.innerText = '₹ ' + interestPart.toLocaleString('en-IN', { minimumFractionDigits: 2, maximumFractionDigits: 2 });
            if (netSettlementEl) netSettlementEl.innerText = '₹ ' + actualOverride.toLocaleString('en-IN', { minimumFractionDigits: 2, maximumFractionDigits: 2 });
            return;
        }

        var effectiveRate = annualRate;
        if (isPremature && penaltyRate > 0) {
            effectiveRate = Math.max(0, annualRate - penaltyRate);
        }

        var holdingDays = Math.max(0, (dRedeem - dOpen) / (1000 * 60 * 60 * 24));
        var t = holdingDays / 365.25;

        var grossInterest = 0;
        if (method === 'Simple') {
            grossInterest = principal * (effectiveRate / 100) * t;
        } else {
            var n = 4;
            if (compFreq === 'Monthly') n = 12;
            else if (compFreq === 'Quarterly') n = 4;
            else if (compFreq === 'Half-Yearly') n = 2;
            else if (compFreq === 'Annually') n = 1;

            if (payoutFreq === 'At maturity') {
                grossInterest = principal * (Math.pow(1 + (effectiveRate / 100) / n, n * t) - 1);
            } else {
                grossInterest = principal * (effectiveRate / 100) * t;
            }
        }

        var interestEarned = Math.max(0, grossInterest - (interestPaidPreviously || 0));
        var netSettlement = principal + interestEarned - manualPenalty - manualTds;
        netSettlement = Math.max(0, Math.round(netSettlement * 100) / 100);
        interestEarned = Math.max(0, Math.round(interestEarned * 100) / 100);

        if (retPrincipalEl) retPrincipalEl.innerText = '₹ ' + principal.toLocaleString('en-IN', { minimumFractionDigits: 2, maximumFractionDigits: 2 });
        if (interestEl) interestEl.innerText = '₹ ' + interestEarned.toLocaleString('en-IN', { minimumFractionDigits: 2, maximumFractionDigits: 2 });
        if (netSettlementEl) netSettlementEl.innerText = '₹ ' + netSettlement.toLocaleString('en-IN', { minimumFractionDigits: 2, maximumFractionDigits: 2 });
    }

    function handleRdMethodChange(prefix) {
        var methodEl = document.getElementById(prefix + 'Method');
        var wrapperEl = document.getElementById(prefix + 'CompoundingWrapper');
        if (!methodEl || !wrapperEl) return;

        if (methodEl.value === 'Simple') {
            wrapperEl.style.display = 'none';
        } else {
            wrapperEl.style.display = 'block';
        }
        recalcNewRdEstimate();
    }

    function recalcNewRdEstimate() {
        var monthlyAmt = parseFloat(document.getElementById('newRdAmount')?.value) || 0;
        var rate = parseFloat(document.getElementById('newRdRate')?.value) || 0;
        var tenureMonths = parseInt(document.getElementById('newRdTenure')?.value, 10) || 0;
        var method = document.getElementById('newRdMethod')?.value || 'Compound';
        var compFreq = document.getElementById('newRdCompoundingFreq')?.value || 'Quarterly';

        var pPrincipal = document.getElementById('newRdPreviewPrincipal');
        var pInterest = document.getElementById('newRdPreviewInterest');
        var pMaturity = document.getElementById('newRdPreviewMaturity');
        var pDesc = document.getElementById('newRdPreviewDateDesc');

        var totalPrincipal = monthlyAmt * tenureMonths;

        if (monthlyAmt <= 0 || tenureMonths <= 0 || rate < 0) {
            if (pPrincipal) pPrincipal.innerText = '₹ ' + totalPrincipal.toFixed(2);
            if (pInterest) pInterest.innerText = '₹ 0.00';
            if (pMaturity) pMaturity.innerText = '₹ ' + totalPrincipal.toFixed(2);
            return;
        }

        var maturity = 0;
        var interest = 0;

        if (method === 'Simple') {
            interest = monthlyAmt * (rate / 100) * ((tenureMonths * (tenureMonths + 1)) / 24);
            maturity = totalPrincipal + interest;
        } else {
            var n = 4;
            if (compFreq === 'Monthly') n = 12;
            else if (compFreq === 'Quarterly') n = 4;
            else if (compFreq === 'Half-Yearly') n = 2;
            else if (compFreq === 'Annually') n = 1;

            var sum = 0;
            for (var m = 1; m <= tenureMonths; m++) {
                var t = (tenureMonths - m + 1) / 12;
                sum += monthlyAmt * Math.pow(1 + (rate / 100) / n, n * t);
            }
            maturity = sum;
            interest = maturity - totalPrincipal;
        }

        interest = Math.max(0, Math.round(interest * 100) / 100);
        maturity = Math.max(totalPrincipal, Math.round(maturity * 100) / 100);

        if (pPrincipal) pPrincipal.innerText = '₹ ' + totalPrincipal.toLocaleString('en-IN', { minimumFractionDigits: 2, maximumFractionDigits: 2 });
        if (pInterest) pInterest.innerText = '₹ ' + interest.toLocaleString('en-IN', { minimumFractionDigits: 2, maximumFractionDigits: 2 });
        if (pMaturity) pMaturity.innerText = '₹ ' + maturity.toLocaleString('en-IN', { minimumFractionDigits: 2, maximumFractionDigits: 2 });
        if (pDesc) pDesc.innerText = 'Full contractual maturity over ' + tenureMonths + ' monthly installments.';
    }

    function recalcRdClosureModal(rdId, principalDeposited, paidCount, totalExpected, annualRate, openingDateStr, maturityDateStr, penaltyRate, interestPaidPreviously) {
        var closureDateStr = document.getElementById('rdClosureDate-' + rdId)?.value;
        var actualOverride = parseFloat(document.getElementById('rdActualSettlement-' + rdId)?.value);
        var manualPenalty = parseFloat(document.getElementById('rdPenalty-' + rdId)?.value) || 0;
        var manualTds = parseFloat(document.getElementById('rdTds-' + rdId)?.value) || 0;

        var retPrincipalEl = document.getElementById('rdPreviewReturnedPrincipal-' + rdId);
        var interestEl = document.getElementById('rdPreviewInterest-' + rdId);
        var netSettlementEl = document.getElementById('rdPreviewNetSettlement-' + rdId);

        if (!closureDateStr) return;

        if (!isNaN(actualOverride) && actualOverride > 0) {
            var interestPart = Math.max(0, actualOverride - principalDeposited);
            if (retPrincipalEl) retPrincipalEl.innerText = '₹ ' + Math.min(principalDeposited, actualOverride).toLocaleString('en-IN', { minimumFractionDigits: 2, maximumFractionDigits: 2 });
            if (interestEl) interestEl.innerText = '₹ ' + interestPart.toLocaleString('en-IN', { minimumFractionDigits: 2, maximumFractionDigits: 2 });
            if (netSettlementEl) netSettlementEl.innerText = '₹ ' + actualOverride.toLocaleString('en-IN', { minimumFractionDigits: 2, maximumFractionDigits: 2 });
            return;
        }

        var effectiveRate = Math.max(0, annualRate - (penaltyRate || 0));
        var dOpen = new Date(openingDateStr);
        var dClose = new Date(closureDateStr);
        var totalDays = Math.max(1, (dClose - dOpen) / (1000 * 60 * 60 * 24));
        var avgHoldingYears = (totalDays / 2) / 365.25;

        var interestEarned = principalDeposited * (effectiveRate / 100) * avgHoldingYears;
        interestEarned = Math.max(0, interestEarned - (interestPaidPreviously || 0));
        var netSettlement = principalDeposited + interestEarned - manualPenalty - manualTds;

        interestEarned = Math.max(0, Math.round(interestEarned * 100) / 100);
        netSettlement = Math.max(0, Math.round(netSettlement * 100) / 100);

        if (retPrincipalEl) retPrincipalEl.innerText = '₹ ' + principalDeposited.toLocaleString('en-IN', { minimumFractionDigits: 2, maximumFractionDigits: 2 });
        if (interestEl) interestEl.innerText = '₹ ' + interestEarned.toLocaleString('en-IN', { minimumFractionDigits: 2, maximumFractionDigits: 2 });
        if (netSettlementEl) netSettlementEl.innerText = '₹ ' + netSettlement.toLocaleString('en-IN', { minimumFractionDigits: 2, maximumFractionDigits: 2 });
    }

    // Modal shown event listeners to initialize previews
    var newFdModalEl = document.getElementById('newFDModal');
    if (newFdModalEl) {
        newFdModalEl.addEventListener('shown.bs.modal', function () {
            handleFdMethodChange('newFd');
            recalcNewFdEstimate();
        });
    }

    var newRdModalEl = document.getElementById('newRDModal');
    if (newRdModalEl) {
        newRdModalEl.addEventListener('shown.bs.modal', function () {
            handleRdMethodChange('newRd');
            recalcNewRdEstimate();
        });
    }
'''

content = content[:pos_script_end] + js_helpers + '\n' + content[pos_script_end:]
print("8. Added JavaScript helpers to <script> successfully.")

with open(r'SpendSmart\Views\Investments\Index.cshtml', 'w', encoding='utf-8') as f:
    f.write(content)

print("ALL STEPS COMPLETED! SpendSmart/Views/Investments/Index.cshtml written successfully. Size:", len(content))
