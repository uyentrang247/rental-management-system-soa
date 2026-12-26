(() => {
    const $ = id => document.getElementById(id);
    const showModal = id => new bootstrap.Modal($(id)).show();
    const payMethod = $('payMethod');
    if (payMethod) {
        const syncBankFields = () => {
            const transfer = payMethod.value === 'VIETQR';
            $('payBankFields').hidden = !transfer;
            $('payBankReference').required = transfer;
            $('payBankTime').required = transfer;
            if (!transfer) {
                $('payBankReference').value = '';
                $('payBankTime').value = '';
            }
        };
        payMethod.addEventListener('change', syncBankFields);
        syncBankFields();
    }
    const remindContract = $('remindUseContract');
    const remindOther = $('remindUseOther');
    const remindEmail = $('remindOtherEmail');
    if (remindContract && remindOther && remindEmail) {
        const syncRecipient = () => {
            remindEmail.disabled = !remindOther.checked;
            remindEmail.required = remindOther.checked;
            if (!remindOther.checked) remindEmail.value = '';
        };
        remindContract.addEventListener('change', syncRecipient);
        remindOther.addEventListener('change', syncRecipient);
        $('remindForm').addEventListener('submit', event => {
            if (remindOther.checked && !confirm(`Gửi thông tin hóa đơn đến ${remindEmail.value.trim()}?`)) event.preventDefault();
        });
    }

    // Đồng bộ lọc Chi nhánh -> Phòng trên thanh bộ lọc trang Hóa đơn
    const filterBranchSel = $('invFilterBranchId');
    const filterRoomSel = $('invFilterRoomId');
    if (filterBranchSel && filterRoomSel) {
        const applyInvoiceFilterBranch = () => {
            const bVal = filterBranchSel.value;
            filterRoomSel.querySelectorAll('optgroup').forEach(group => {
                const match = !bVal || group.dataset.branchId === bVal;
                group.hidden = !match;
                group.disabled = !match;
            });
            filterRoomSel.querySelectorAll('option[data-branch-id]').forEach(opt => {
                const match = !bVal || opt.dataset.branchId === bVal;
                opt.hidden = !match;
                opt.disabled = !match;
            });
            const cur = filterRoomSel.options[filterRoomSel.selectedIndex];
            if (cur && cur.value && cur.disabled) filterRoomSel.value = '';
        };
        filterBranchSel.addEventListener('change', applyInvoiceFilterBranch);
        applyInvoiceFilterBranch();
    }

    // ==================== LẬP HÓA ĐƠN THỐNG NHẤT (CHỌN TẤT CẢ HOẶC CHỌN LẺ) ====================
    const createModalEl = $('createInvoicesModal');
    const createForm = $('createInvoicesForm');
    if (createModalEl && createForm) {
        const monthSel = $('genInvMonth');
        const yearInput = $('genInvYear');
        const branchSel = $('genInvBranchId');
        const elecPriceInput = $('genElecPrice');
        const waterPriceInput = $('genWaterPrice');
        const svcPriceInput = $('genServicePrice');
        const saveDefaultChk = $('genSaveDefault');
        const notesInput = $('genInvNotes');
        const summaryEl = $('genPeriodSummary');
        const selectionBar = $('genSelectionBar');
        const selectedHint = $('genSelectedHint');
        const checkAllBox = $('genCheckAll');
        const btnSelectAll = $('btnGenSelectAll');
        const btnClearAll = $('btnGenClearAll');
        const btnApplyDefaultSvc = $('btnApplyDefaultService');
        const btnReload = $('btnGenReloadPreview');
        const roomsBody = $('genRoomsBody');
        const feedbackBox = $('genFeedbackBox');
        const footerTotal = $('genFooterTotal');
        const btnSubmit = $('btnGenSubmit');

        let previewRooms = [];
        let pricingDirty = false;
        let loadSeq = 0;

        const fmtVnd = n => Math.round(Number(n) || 0).toLocaleString('vi-VN') + ' đ';

        function setFeedback(type, msg) {
            if (!msg) {
                feedbackBox.classList.add('d-none');
                feedbackBox.textContent = '';
                return;
            }
            feedbackBox.className = `alert alert-${type} py-2 small mb-0 mt-2`;
            feedbackBox.textContent = msg;
        }

        function getUnitPrices() {
            return {
                elec: Math.max(0, Number(elecPriceInput.value) || 0),
                water: Math.max(0, Number(waterPriceInput.value) || 0),
                svc: Math.max(0, Number(svcPriceInput.value) || 0)
            };
        }

        function recalcTotals() {
            const { elec, water } = getUnitPrices();
            let selectedCount = 0;
            let grandTotal = 0;

            previewRooms.forEach(item => {
                const elecAmt = item.electricityUsed * elec;
                const waterAmt = item.waterUsed * water;
                const svcAmt = Math.max(0, Number(item.serviceCharge) || 0);
                const total = item.monthlyRent + elecAmt + waterAmt + svcAmt + item.maintenanceCharge;

                if (item.breakdownEl) {
                    item.breakdownEl.textContent =
                        `Phòng ${fmtVnd(item.monthlyRent)} • Điện ${fmtVnd(elecAmt)} (${item.electricityUsed} kWh) • Nước ${fmtVnd(waterAmt)} (${item.waterUsed} m³)`;
                }
                if (item.totalEl) {
                    item.totalEl.textContent = fmtVnd(total);
                }
                if (item.checked) {
                    selectedCount++;
                    grandTotal += total;
                }
            });

            if (checkAllBox) {
                checkAllBox.checked = previewRooms.length > 0 && selectedCount === previewRooms.length;
                checkAllBox.indeterminate = selectedCount > 0 && selectedCount < previewRooms.length;
            }
            if (selectedHint) {
                selectedHint.textContent = `Đang chọn ${selectedCount} / ${previewRooms.length} phòng sẵn sàng`;
            }
            footerTotal.textContent = `Đã chọn: ${selectedCount} phòng • Tổng tạm tính: ${fmtVnd(grandTotal)}`;
            btnSubmit.disabled = selectedCount === 0;
            btnSubmit.textContent = selectedCount > 0
                ? `Phát hành ${selectedCount} hóa đơn`
                : 'Phát hành hóa đơn';
        }

        function renderPreview(data) {
            previewRooms = [];
            roomsBody.replaceChildren();
            setFeedback('', '');

            if (!pricingDirty && data) {
                elecPriceInput.value = Math.round(data.electricityUnitPrice ?? 3500);
                waterPriceInput.value = Math.round(data.waterUnitPrice ?? 15000);
                svcPriceInput.value = Math.round(data.defaultServiceCharge ?? 100000);
            }

            // Render summary line cleanly with DOM nodes
            summaryEl.replaceChildren();
            const prefix = document.createElement('span');
            prefix.textContent = `Kỳ T${data.billingMonth}/${data.billingYear}: `;
            summaryEl.appendChild(prefix);

            const readyStrong = document.createElement('strong');
            readyStrong.className = data.readyCount > 0 ? 'text-success' : 'text-muted';
            readyStrong.textContent = `${data.readyCount} sẵn sàng`;
            summaryEl.appendChild(readyStrong);

            const sep1 = document.createElement('span');
            sep1.textContent = ` · ${data.invoicedCount} đã lập · ${data.missingMeterCount} chưa chốt điện nước`;
            summaryEl.appendChild(sep1);

            if (data.missingMeterCount > 0) {
                const missingCodes = (data.missingMeterRooms || []).map(r => r.roomCode).slice(0, 5).join(', ');
                const extra = data.missingMeterCount > 5 ? '...' : '';
                if (missingCodes) {
                    const namesSpan = document.createElement('span');
                    namesSpan.textContent = ` (${missingCodes}${extra}) `;
                    summaryEl.appendChild(namesSpan);
                }
                const meterLink = document.createElement('a');
                meterLink.href = '/Billing/Meters';
                meterLink.className = 'fw-semibold text-decoration-none';
                meterLink.textContent = 'Ghi chỉ số →';
                summaryEl.appendChild(meterLink);
            }

            if (data.commerceReachable === false) {
                const warn = document.createElement('div');
                warn.className = 'text-warning-emphasis mt-1';
                warn.textContent = 'Lưu ý: Chưa kết nối được Commerce Service để xem trước phí sửa chữa.';
                summaryEl.appendChild(warn);
            }

            const readyList = Array.isArray(data.readyRooms) ? data.readyRooms : [];
            if (readyList.length === 0) {
                selectionBar.classList.add('d-none');
                checkAllBox.checked = false;
                checkAllBox.indeterminate = false;
                const tr = document.createElement('tr');
                const td = document.createElement('td');
                td.colSpan = 5;
                td.className = 'text-center text-muted py-4';
                td.textContent = data.missingMeterCount > 0
                    ? `Chưa có phòng nào chốt chỉ số điện nước cho kỳ T${data.billingMonth}/${data.billingYear}. Hãy ghi chỉ số trước khi lập hóa đơn.`
                    : `Không còn phòng nào chờ lập hóa đơn cho kỳ T${data.billingMonth}/${data.billingYear}.`;
                tr.appendChild(td);
                roomsBody.appendChild(tr);
                recalcTotals();
                return;
            }

            selectionBar.classList.remove('d-none');
            readyList.forEach(room => {
                const state = {
                    ...room,
                    checked: true,
                    serviceCharge: Math.round(room.suggestedServiceCharge ?? 0),
                    checkboxEl: null,
                    svcInputEl: null,
                    breakdownEl: null,
                    totalEl: null
                };

                const tr = document.createElement('tr');
                if (room.hasAnomalyWarning) tr.className = 'table-warning';

                const tdCheck = document.createElement('td');
                tdCheck.className = 'text-center';
                const chk = document.createElement('input');
                chk.type = 'checkbox';
                chk.className = 'form-check-input';
                chk.checked = true;
                chk.setAttribute('aria-label', `Chọn phòng ${room.roomCode}`);
                chk.addEventListener('change', () => {
                    state.checked = chk.checked;
                    recalcTotals();
                });
                state.checkboxEl = chk;
                tdCheck.appendChild(chk);

                const tdRoom = document.createElement('td');
                const codeDiv = document.createElement('div');
                codeDiv.className = 'fw-semibold text-nowrap';
                codeDiv.textContent = room.roomCode;
                if (room.hasAnomalyWarning) {
                    const warnBadge = document.createElement('span');
                    warnBadge.className = 'badge bg-warning text-dark ms-1';
                    warnBadge.style.fontSize = '0.68rem';
                    warnBadge.textContent = '⚠ Cao bất thường';
                    codeDiv.appendChild(warnBadge);
                }
                const tenantDiv = document.createElement('div');
                tenantDiv.className = 'text-muted';
                tenantDiv.style.fontSize = '0.78rem';
                tenantDiv.textContent = [room.branchName, room.tenantName].filter(Boolean).join(' · ');
                tdRoom.append(codeDiv, tenantDiv);

                const tdDetail = document.createElement('td');
                const breakdownDiv = document.createElement('div');
                state.breakdownEl = breakdownDiv;
                tdDetail.appendChild(breakdownDiv);
                if (room.maintenanceCharge > 0) {
                    const mBadge = document.createElement('span');
                    mBadge.className = 'badge bg-info text-dark mt-1';
                    mBadge.style.fontSize = '0.72rem';
                    mBadge.textContent = `+ Sửa chữa (${room.maintenanceTicketCount} phiếu): ${fmtVnd(room.maintenanceCharge)}`;
                    tdDetail.appendChild(mBadge);
                }

                const tdSvc = document.createElement('td');
                const svcInp = document.createElement('input');
                svcInp.type = 'number';
                svcInp.min = '0';
                svcInp.step = '10000';
                svcInp.className = 'form-control form-control-sm text-end';
                svcInp.style.minHeight = '32px';
                svcInp.value = String(state.serviceCharge);
                svcInp.title = room.hasPreviousServiceCharge
                    ? 'Gợi ý từ hóa đơn kỳ gần nhất của phòng này'
                    : 'Theo phí dịch vụ mặc định';
                svcInp.addEventListener('input', () => {
                    state.serviceCharge = Math.max(0, Number(svcInp.value) || 0);
                    recalcTotals();
                });
                state.svcInputEl = svcInp;
                tdSvc.appendChild(svcInp);

                const tdTotal = document.createElement('td');
                tdTotal.className = 'text-end fw-bold text-nowrap';
                state.totalEl = tdTotal;

                tr.append(tdCheck, tdRoom, tdDetail, tdSvc, tdTotal);
                roomsBody.appendChild(tr);
                previewRooms.push(state);
            });

            recalcTotals();
        }

        async function loadBatchPreview() {
            const seq = ++loadSeq;
            const month = parseInt(monthSel.value || '1', 10);
            const year = parseInt(yearInput.value || '2026', 10);
            const branchVal = branchSel?.value || '';
            const branchQuery = branchVal ? `&branchId=${encodeURIComponent(branchVal)}` : '';
            setFeedback('', '');
            summaryEl.textContent = `Đang tải danh sách phòng kỳ T${month}/${year}...`;
            roomsBody.innerHTML = '<tr><td colspan="5" class="text-center text-muted py-4">Đang tải dữ liệu...</td></tr>';
            btnSubmit.disabled = true;

            try {
                const resp = await fetch(`/Billing/BatchInvoicePreview?month=${encodeURIComponent(month)}&year=${encodeURIComponent(year)}${branchQuery}`);
                const payload = await resp.json();
                if (seq !== loadSeq) return;
                if (!resp.ok || !payload?.success || !payload?.data) {
                    summaryEl.textContent = '';
                    roomsBody.innerHTML = '<tr><td colspan="5" class="text-center text-danger py-3">Không tải được danh sách phòng.</td></tr>';
                    setFeedback('danger', payload?.message || 'Không tải được dữ liệu xem trước.');
                    return;
                }
                renderPreview(payload.data);
            } catch {
                if (seq !== loadSeq) return;
                summaryEl.textContent = '';
                roomsBody.innerHTML = '<tr><td colspan="5" class="text-center text-danger py-3">Lỗi kết nối Billing Service.</td></tr>';
                setFeedback('danger', 'Không thể kết nối máy chủ để tải danh sách phòng.');
            }
        }

        function setAllChecked(checked) {
            previewRooms.forEach(item => {
                item.checked = checked;
                if (item.checkboxEl) item.checkboxEl.checked = checked;
            });
            recalcTotals();
        }

        createModalEl.addEventListener('show.bs.modal', () => {
            pricingDirty = false;
            if (saveDefaultChk) saveDefaultChk.checked = false;
            loadBatchPreview();
        });

        monthSel.addEventListener('change', loadBatchPreview);
        yearInput.addEventListener('change', loadBatchPreview);
        branchSel?.addEventListener('change', loadBatchPreview);
        btnReload?.addEventListener('click', loadBatchPreview);

        [elecPriceInput, waterPriceInput].forEach(el => el.addEventListener('input', () => {
            pricingDirty = true;
            recalcTotals();
        }));
        svcPriceInput.addEventListener('input', () => { pricingDirty = true; });

        btnApplyDefaultSvc?.addEventListener('click', () => {
            const val = Math.max(0, Number(svcPriceInput.value) || 0);
            previewRooms.forEach(item => {
                item.serviceCharge = val;
                if (item.svcInputEl) item.svcInputEl.value = String(val);
            });
            recalcTotals();
        });

        checkAllBox?.addEventListener('change', () => setAllChecked(checkAllBox.checked));
        btnSelectAll?.addEventListener('click', () => setAllChecked(true));
        btnClearAll?.addEventListener('click', () => setAllChecked(false));

        createForm.addEventListener('submit', async e => {
            e.preventDefault();
            setFeedback('', '');
            const selected = previewRooms.filter(r => r.checked);
            if (selected.length === 0) {
                setFeedback('warning', 'Vui lòng chọn ít nhất 1 phòng để phát hành hóa đơn.');
                return;
            }

            const { elec, water, svc } = getUnitPrices();
            const token = createForm.querySelector('input[name="__RequestVerificationToken"]')?.value || '';
            const payload = {
                billingMonth: parseInt(monthSel.value, 10),
                billingYear: parseInt(yearInput.value, 10),
                defaultElectricityUnitPrice: elec,
                defaultWaterUnitPrice: water,
                defaultServiceCharge: svc,
                notes: notesInput.value.trim() || null,
                savePricingAsDefault: Boolean(saveDefaultChk?.checked),
                items: selected.map(r => ({
                    roomId: r.roomId,
                    serviceCharge: Math.max(0, Number(r.serviceCharge) || 0)
                }))
            };

            const origText = btnSubmit.textContent;
            btnSubmit.disabled = true;
            btnSubmit.innerHTML = '<span class="spinner-border spinner-border-sm me-1"></span>Đang phát hành...';

            try {
                const resp = await fetch('/Billing/GenerateSelectedInvoices', {
                    method: 'POST',
                    headers: {
                        'Content-Type': 'application/json',
                        'RequestVerificationToken': token
                    },
                    body: JSON.stringify(payload)
                });
                const result = await resp.json();
                if (resp.ok && result?.success) {
                    setFeedback('success', result.message || 'Phát hành hóa đơn thành công.');
                    setTimeout(() => window.location.reload(), 650);
                } else {
                    setFeedback('danger', result?.message || 'Phát hành hóa đơn thất bại.');
                    btnSubmit.disabled = false;
                    btnSubmit.textContent = origText;
                }
            } catch {
                setFeedback('danger', 'Lỗi kết nối máy chủ khi phát hành hóa đơn.');
                btnSubmit.disabled = false;
                btnSubmit.textContent = origText;
            }
        });
    }

    let qrPollTimer = null;
    let qrCurrentInvoiceId = null;
    let qrLastPaidAmount = 0;
    let qrCurrentRemaining = 0;
    let qrBaseImageUrl = '';
    let qrDidUpdate = false;

    const qrModalEl = $('qrModal');
    const qrModeFull = $('qrModeFull');
    const qrModePartial = $('qrModePartial');
    const qrCustomWrap = $('qrCustomAmountWrap');
    const qrCustomInput = $('qrCustomAmount');
    const qrCustomHint = $('qrCustomAmountHint');
    const qrCurrentBadge = $('qrCurrentAmountBadge');
    const btnQrApplyCustom = $('btnQrApplyCustom');
    const fmtVnMoney = n => Math.round(Number(n) || 0).toLocaleString('vi-VN') + ' đ';
    const fmtVnDateTime = iso => {
        if (!iso) return '-';
        const d = new Date(iso);
        return Number.isNaN(d.getTime()) ? String(iso) : d.toLocaleString('vi-VN');
    };

    function buildQrUrlWithAmount(baseUrl, amount) {
        if (!baseUrl) return '';
        try {
            const url = new URL(baseUrl);
            url.searchParams.set('amount', String(Math.max(1000, Math.round(amount))));
            return url.toString();
        } catch {
            return baseUrl;
        }
    }

    function applyQrMode(isPartial) {
        if (!qrCustomWrap || !qrCustomInput || !qrCurrentBadge) return;
        qrCustomWrap.classList.toggle('d-none', !isPartial);
        if (!isPartial) {
            $('qrImage').src = buildQrUrlWithAmount(qrBaseImageUrl, qrCurrentRemaining);
            qrCurrentBadge.classList.add('d-none');
            qrCurrentBadge.textContent = '';
            return;
        }
        qrCustomInput.max = String(qrCurrentRemaining);
        if (qrCustomHint) {
            qrCustomHint.className = 'form-text mb-0';
            qrCustomHint.textContent = `Nhập từ 1.000 đ đến ${fmtVnMoney(qrCurrentRemaining)} rồi bấm Tạo mã QR.`;
        }
        qrCustomInput.focus();
    }

    function applyCustomQrAmount() {
        if (!qrCustomInput || !qrCurrentBadge) return;
        const val = Math.round(Number(qrCustomInput.value) || 0);
        if (val < 1000 || val > qrCurrentRemaining) {
            if (qrCustomHint) {
                qrCustomHint.className = 'form-text text-danger mb-0';
                qrCustomHint.textContent = `Số tiền phải từ 1.000 đ đến ${fmtVnMoney(qrCurrentRemaining)}.`;
            }
            return;
        }
        if (qrCustomHint) {
            qrCustomHint.className = 'form-text text-success mb-0';
            qrCustomHint.textContent = `Đã tạo mã VietQR cho số tiền ${fmtVnMoney(val)}.`;
        }
        $('qrImage').src = buildQrUrlWithAmount(qrBaseImageUrl, val);
        qrCurrentBadge.textContent = `Mã QR hiện tại đang tạo cho số tiền: ${fmtVnMoney(val)}`;
        qrCurrentBadge.classList.remove('d-none');
    }

    qrModeFull?.addEventListener('change', () => { if (qrModeFull.checked) applyQrMode(false); });
    qrModePartial?.addEventListener('change', () => { if (qrModePartial.checked) applyQrMode(true); });
    btnQrApplyCustom?.addEventListener('click', applyCustomQrAmount);
    qrCustomInput?.addEventListener('keydown', e => {
        if (e.key === 'Enter') {
            e.preventDefault();
            applyCustomQrAmount();
        }
    });

    function stopQrPolling() {
        if (qrPollTimer) {
            clearInterval(qrPollTimer);
            qrPollTimer = null;
        }
    }

    async function pollQrPaymentStatus(manualTrigger = false) {
        if (!qrCurrentInvoiceId) return;
        const btnCheck = $('btnQrCheckNow');
        if (manualTrigger && btnCheck) btnCheck.disabled = true;

        try {
            const resp = await fetch(`/Billing/InvoicePaymentStatus/${qrCurrentInvoiceId}`, { cache: 'no-store' });
            if (!resp.ok) return;
            const payload = await resp.json();
            const st = payload?.data;
            if (!st) return;

            const newPaid = Number(st.paidAmount || 0);
            const newRem = Math.max(0, Number(st.remainingAmount || 0));
            const latest = st.latestPayment;
            const realTime = latest?.bankTransferredAt || latest?.paidAt || st.paidAt;

            if (st.status === 'PAID' || newRem <= 0) {
                stopQrPolling();
                qrDidUpdate = true;
                $('qrActiveBlock')?.classList.add('d-none');
                $('qrSuccessBlock')?.classList.remove('d-none');
                $('qrSuccessSummary').textContent = `Hóa đơn ${st.invoiceCode} đã thanh toán đủ ${fmtVnMoney(st.totalAmount)}.`;
                $('qrSuccessTime').textContent = fmtVnDateTime(realTime);
                $('qrSuccessRef').textContent = latest?.bankTransactionReference || '-';
                return;
            }

            if (newPaid > qrLastPaidAmount) {
                const delta = newPaid - qrLastPaidAmount;
                qrLastPaidAmount = newPaid;
                qrCurrentRemaining = newRem;
                if (st.vietQrImageUrl) qrBaseImageUrl = st.vietQrImageUrl;
                qrDidUpdate = true;

                $('qrPaidAmount').textContent = fmtVnMoney(newPaid);
                $('qrAmount').textContent = fmtVnMoney(newRem);
                if (qrModeFull) qrModeFull.checked = true;
                if (qrCustomInput) qrCustomInput.value = '';
                applyQrMode(false);

                const partialEl = $('qrPartialNotice');
                if (partialEl) {
                    const refPart = latest?.bankTransactionReference ? ` (Mã NH: ${latest.bankTransactionReference})` : '';
                    partialEl.textContent = `✔ Đã nhận +${fmtVnMoney(delta)} lúc ${fmtVnDateTime(realTime)}${refPart}. Mã VietQR đã cập nhật theo số còn lại ${fmtVnMoney(newRem)}.`;
                    partialEl.classList.remove('d-none');
                }
            }
        } catch {
            // Bỏ qua lỗi mạng thoáng qua, lần poll tiếp theo sẽ tự kiểm tra lại
        } finally {
            if (manualTrigger && btnCheck) btnCheck.disabled = false;
        }
    }

    $('btnQrCheckNow')?.addEventListener('click', () => pollQrPaymentStatus(true));
    $('btnQrReloadSuccess')?.addEventListener('click', () => window.location.reload());
    if (qrModalEl) {
        qrModalEl.addEventListener('hidden.bs.modal', () => {
            stopQrPolling();
            qrCurrentInvoiceId = null;
            if (qrDidUpdate) window.location.reload();
        });
    }

    const actions = {
        detail: async (id, code, room, tenant, status, totalRaw, paidRaw, rCharge, eCharge, wCharge, sCharge, mCharge, total, paid, rem, due, notes, paidAtText) => {
            $('dtCode').innerText = code;
            $('dtRoom').innerText = room;
            $('dtTenant').innerText = tenant;
            $('dtDue').innerText = due;
            const paidAtWrap = $('dtPaidAtWrap');
            if (paidAtWrap) {
                if (paidAtText) {
                    $('dtPaidAt').innerText = paidAtText;
                    paidAtWrap.classList.remove('d-none');
                } else {
                    paidAtWrap.classList.add('d-none');
                }
            }
            $('dtRoomCharge').innerText = rCharge + ' đ';
            $('dtElec').innerText = eCharge + ' đ';
            $('dtWater').innerText = wCharge + ' đ';
            $('dtService').innerText = sCharge + ' đ';
            $('dtMaint').innerText = mCharge + ' đ';
            $('dtTotal').innerText = total + ' đ';
            $('dtPaid').innerText = paid + ' đ';
            $('dtRem').innerText = rem + ' đ';
            $('dtNotes').innerText = notes || 'Không có';

            const badge = $('dtStatusBadge');
            badge.innerText = status;
            badge.className = 'badge ms-2 ' + (status === 'PAID' ? 'bg-success' : (status === 'PARTIALLY_PAID' ? 'bg-warning text-dark' : 'bg-danger'));

            const percent = totalRaw > 0 ? Math.min(100, Math.round((paidRaw / totalRaw) * 100)) : 0;
            const bar = $('dtProgressBar');
            bar.style.width = percent + '%';
            bar.className = 'progress-bar ' + (percent >= 100 ? 'bg-success' : (percent > 0 ? 'bg-warning' : 'bg-danger'));
            $('dtProgressText').innerText = `${percent}% (${paid} / ${total} đ)`;

            const tbody = $('dtPaymentHistoryBody');
            tbody.innerHTML = '<tr><td colspan="5" class="text-center text-muted py-3">Đang tải lịch sử...</td></tr>';
            showModal('detailModal');

            try {
                const resp = await fetch('/Billing/PaymentHistory/' + id);
                const list = (await resp.json()).data || [];
                if (!list.length) {
                    tbody.innerHTML = '<tr><td colspan="5" class="text-center text-muted py-3">Chưa có giao dịch thanh toán nào.</td></tr>';
                    return;
                }
                tbody.replaceChildren();
                list.forEach((p, idx) => {
                    const row = document.createElement('tr');
                    const realTime = p.bankTransferredAt || p.paidAt;
                    [list.length - idx, fmtVnDateTime(realTime),
                    p.paymentMethod === 'VIETQR' ? 'VietQR' : 'Tiền mặt',
                    '+' + Number(p.amount).toLocaleString('vi-VN') + ' đ',
                    [p.bankTransactionReference ? `Mã NH: ${p.bankTransactionReference}` : '',
                     p.recordedByUserId ? `Xác nhận bởi #${p.recordedByUserId}` : 'Tự động (Webhook)', p.notes || ''].filter(Boolean).join(' · ') || '-']
                        .forEach((val, i) => {
                            const td = document.createElement('td');
                            td.textContent = String(val);
                            if (i === 0) td.className = 'text-center fw-semibold';
                            if (i === 3) td.className = 'text-end fw-bold text-success';
                            row.appendChild(td);
                        });
                    tbody.appendChild(row);
                });
            } catch {
                tbody.innerHTML = '<tr><td colspan="5" class="text-center text-danger py-3">Không tải được lịch sử thanh toán.</td></tr>';
            }
        },
        qr: (id, code, room, totalRaw, paidRaw, remRaw, imgUrl, bankId, accNo, accName) => {
            stopQrPolling();
            qrCurrentInvoiceId = id;
            qrLastPaidAmount = Number(paidRaw || 0);
            qrCurrentRemaining = Math.max(0, Number(remRaw || 0));
            qrBaseImageUrl = imgUrl || '';
            qrDidUpdate = false;

            $('qrInvoiceCode').innerText = code;
            $('qrRoomCode').innerText = room;
            $('qrPaidAmount').innerText = fmtVnMoney(paidRaw);
            $('qrAmount').innerText = fmtVnMoney(remRaw);
            $('qrImage').src = qrBaseImageUrl;
            $('qrBankInfo').innerText = bankId || '-';
            $('qrAccountNo').innerText = accNo || '-';
            $('qrAccountName').innerText = accName || '-';
            $('qrTransferContent').innerText = 'Thanh toan ' + code;

            if (qrModeFull) qrModeFull.checked = true;
            if (qrCustomInput) qrCustomInput.value = '';
            applyQrMode(false);

            $('qrActiveBlock')?.classList.remove('d-none');
            $('qrSuccessBlock')?.classList.add('d-none');
            $('qrPartialNotice')?.classList.add('d-none');

            showModal('qrModal');
            qrPollTimer = setInterval(() => pollQrPaymentStatus(false), 3000);
        },
        pay: (id, code, remaining) => {
            $('payInvoiceId').value = id;
            $('payInvoiceCode').innerText = code;
            $('payAmount').value = remaining;
            $('payAmount').max = remaining;
            $('payIdempotencyKey').value = `pay-${id}-${Date.now()}`;
            $('payBankReference').value = '';
            $('payBankTime').value = '';
            $('payMethod').value = 'VIETQR';
            $('payBankFields').hidden = false;
            $('payBankReference').required = true;
            $('payBankTime').required = true;
            showModal('payModal');
        },
        sim: (id, code, remainingText, remainingRaw) => {
            $('simInvoiceId').value = id;
            $('simInvoiceCode').innerText = code;
            $('simAmountText').innerText = remainingText;
            $('simAmount').value = remainingRaw;
            $('simAmount').max = remainingRaw;
            $('simTxId').value = `BANK-${code}-${Date.now()}`;
            showModal('simWebhookModal');
        },
        remind: (id, code, room, tenant, remainingText) => {
            if (remindContract) {
                remindContract.checked = true;
                remindOther.checked = false;
                remindEmail.value = '';
                remindEmail.disabled = true;
                remindEmail.required = false;
            }
            $('remindInvoiceId').value = id;
            $('remindInvoiceCode').innerText = code;
            $('remindSummary').innerText = `Phòng ${room} • Khách thuê: ${tenant} • Còn nợ: ${remainingText} đ`;
            showModal('remindModal');
        },
        edit: (id, code, serviceCharge, notes) => {
            $('editInvId').value = id;
            $('editInvCode').innerText = code;
            $('editInvService').value = serviceCharge;
            $('editInvNotes').value = notes;
            showModal('editInvoiceModal');
        },
        del: (id, code) => {
            $('delInvId').value = id;
            $('delInvCode').innerText = code;
            showModal('deleteInvoiceModal');
        }
    };

    document.querySelectorAll('[data-invoice-action]').forEach(btn => {
        btn.addEventListener('click', () => {
            const fn = actions[btn.dataset.invoiceAction];
            if (fn) fn(...JSON.parse(btn.dataset.args));
        });
    });
})();
