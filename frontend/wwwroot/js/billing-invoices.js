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

    const meterSelect = $('invMeterSelect');
    if (meterSelect) {
        meterSelect.addEventListener('change', () => {
            if (!meterSelect.value) {
                ['invRoomId', 'invRoomCode', 'invRoomCodeDisplay', 'invMonth', 'invYear', 'invTenantName', 'invTenantUserId']
                    .forEach(k => { $(k).value = ''; });
                return;
            }
            const [roomId, roomCode, month, year, tenantName, tenantUid, rent] = meterSelect.value.split('|');
            $('invRoomId').value = roomId;
            $('invRoomCode').value = roomCode;
            $('invRoomCodeDisplay').value = roomCode;
            $('invMonth').value = month;
            $('invYear').value = year;
            $('invTenantName').value = tenantName;
            $('invTenantUserId').value = tenantUid;
            $('invMonthlyRent').value = rent;
        });
    }

    const actions = {
        detail: async (id, code, room, tenant, status, totalRaw, paidRaw, rCharge, eCharge, wCharge, sCharge, mCharge, total, paid, rem, due, notes) => {
            $('dtCode').innerText = code;
            $('dtRoom').innerText = room;
            $('dtTenant').innerText = tenant;
            $('dtDue').innerText = due;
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
                    [list.length - idx, new Date(p.paidAt).toLocaleString('vi-VN'),
                    p.paymentMethod === 'VIETQR' ? 'VietQR' : 'Tiền mặt',
                    '+' + Number(p.amount).toLocaleString('vi-VN') + ' đ',
                    [p.bankTransactionReference ? `Mã NH: ${p.bankTransactionReference}` : '',
                     p.bankTransferredAt ? `NH: ${new Date(p.bankTransferredAt).toLocaleString('vi-VN')}` : '',
                     p.recordedByUserId ? `Xác nhận bởi #${p.recordedByUserId}` : '', p.notes || ''].filter(Boolean).join(' · ') || '-']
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
        qr: (code, room, amount, imgUrl, bankId, accNo, accName) => {
            $('qrInvoiceCode').innerText = code;
            $('qrRoomCode').innerText = room;
            $('qrAmount').innerText = amount;
            $('qrImage').src = imgUrl;
            $('qrBankInfo').innerText = bankId || '-';
            $('qrAccountNo').innerText = accNo || '-';
            $('qrAccountName').innerText = accName || '-';
            $('qrTransferContent').innerText = 'Thanh toan ' + code;
            showModal('qrModal');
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
