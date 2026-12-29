(() => {
    const roomSel = document.getElementById('recordRoomId');
    const branchFilterSel = document.getElementById('recordBranchFilter');
    const roomCodeInput = document.getElementById('recordRoomCode');
    const monthInput = document.getElementById('recordMonth');
    const yearInput = document.getElementById('recordYear');
    const eOld = document.getElementById('recordElecOld');
    const eNew = document.getElementById('recordElecNew');
    const wOld = document.getElementById('recordWaterOld');
    const wNew = document.getElementById('recordWaterNew');
    const prevInfo = document.getElementById('prevMeterInfo');
    const preview = document.getElementById('meterUsagePreview');
    const warnBox = document.getElementById('meterAnomalyWarn');
    const errBox = document.getElementById('meterInvalidErr');
    const saveBtn = document.getElementById('btnSaveMeter');

    function setOldLocked(locked) {
        [eOld, wOld].forEach(el => {
            if (!el) return;
            el.readOnly = locked;
            el.classList.toggle('bg-light', locked);
        });
    }

    function updatePreview() {
        if (!eOld || !eNew || !wOld || !wNew) return;
        const eo = parseInt(eOld.value || '0', 10);
        const en = parseInt(eNew.value || '0', 10);
        const wo = parseInt(wOld.value || '0', 10);
        const wn = parseInt(wNew.value || '0', 10);
        const eUsed = en - eo;
        const wUsed = wn - wo;

        if (en < eo || wn < wo || eo < 0 || wo < 0) {
            errBox.textContent = 'Chỉ số cuối kỳ không được nhỏ hơn chỉ số đầu kỳ (và không âm).';
            errBox.classList.remove('d-none');
            warnBox.classList.add('d-none');
            preview.textContent = '';
            if (saveBtn) saveBtn.disabled = true;
            return;
        }

        errBox.classList.add('d-none');
        if (saveBtn) saveBtn.disabled = false;
        preview.innerHTML = `Tiêu thụ: <strong>${eUsed} kWh</strong> điện · <strong>${wUsed} m³</strong> nước`;

        if (eUsed > 500 || wUsed > 50) {
            warnBox.textContent = `Cảnh báo: Mức tiêu thụ cao bất thường (${eUsed} kWh / ${wUsed} m³). Kiểm tra kỹ để tránh nhập dư số 0!`;
            warnBox.classList.remove('d-none');
        } else {
            warnBox.classList.add('d-none');
        }
    }

    async function loadPreviousMeter() {
        if (!roomSel) return;
        const opt = roomSel.options[roomSel.selectedIndex];
        roomCodeInput.value = opt?.dataset?.roomCode || '';
        const roomId = roomSel.value;
        if (!roomId) {
            setOldLocked(false);
            prevInfo.className = 'small mb-2 text-muted';
            prevInfo.textContent = 'Chọn phòng để tự động tải chỉ số kỳ trước.';
            updatePreview();
            return;
        }

        try {
            const url = `/Billing/PreviousMeter?roomId=${roomId}&month=${monthInput.value}&year=${yearInput.value}`;
            const res = await fetch(url);
            const json = await res.json();
            if (json?.success && json.data) {
                const d = json.data;
                eOld.value = d.electricityNew;
                wOld.value = d.waterNew;
                if (parseInt(eNew.value || '0', 10) < d.electricityNew) eNew.value = d.electricityNew;
                if (parseInt(wNew.value || '0', 10) < d.waterNew) wNew.value = d.waterNew;
                setOldLocked(true);
                prevInfo.className = 'small mb-2 text-success fw-semibold';
                prevInfo.textContent = `Khóa theo cuối kỳ T${d.billingMonth}/${d.billingYear} (Điện: ${d.electricityNew}, Nước: ${d.waterNew}).`;
            } else {
                setOldLocked(false);
                prevInfo.className = 'small mb-2 text-primary';
                prevInfo.textContent = 'Kỳ đầu tiên — nhập chỉ số công tơ lúc bàn giao phòng.';
            }
        } catch {
            setOldLocked(false);
            prevInfo.className = 'small mb-2 text-danger';
            prevInfo.textContent = 'Không tải được chỉ số kỳ trước.';
        }
        updatePreview();
    }

    [roomSel, monthInput, yearInput].forEach(el => el?.addEventListener('change', loadPreviousMeter));
    [eOld, eNew, wOld, wNew].forEach(el => el?.addEventListener('input', updatePreview));

    function applyManualBranchFilter() {
        if (!branchFilterSel || !roomSel) return;
        const selectedBranch = branchFilterSel.value;
        roomSel.querySelectorAll('optgroup').forEach(group => {
            const match = !selectedBranch || group.dataset.branchId === selectedBranch;
            group.hidden = !match;
            group.disabled = !match;
        });
        roomSel.querySelectorAll('option[data-branch-id]').forEach(opt => {
            const match = !selectedBranch || opt.dataset.branchId === selectedBranch;
            opt.hidden = !match;
            opt.disabled = !match;
        });

        const currentOpt = roomSel.options[roomSel.selectedIndex];
        if (currentOpt && currentOpt.value && currentOpt.disabled) {
            roomSel.value = '';
            loadPreviousMeter();
        }
    }

    if (branchFilterSel) {
        branchFilterSel.addEventListener('change', applyManualBranchFilter);
        applyManualBranchFilter();
    }

    window.openEditMeterModal = (id, roomCode, period, eo, en, wo, wn, hasPrev) => {
        document.getElementById('editMeterId').value = id;
        document.getElementById('editMeterLabel').textContent = `${roomCode} (${period})`;
        const eoEl = document.getElementById('editElecOld');
        const woEl = document.getElementById('editWaterOld');
        eoEl.value = eo;
        document.getElementById('editElecNew').value = en;
        woEl.value = wo;
        document.getElementById('editWaterNew').value = wn;

        eoEl.readOnly = hasPrev;
        woEl.readOnly = hasPrev;
        eoEl.classList.toggle('bg-light', hasPrev);
        woEl.classList.toggle('bg-light', hasPrev);
        document.getElementById('editPrevHint').classList.toggle('d-none', !hasPrev);
        new bootstrap.Modal(document.getElementById('editMeterModal')).show();
    };

    window.openDeleteMeterModal = (id, roomCode, period) => {
        document.getElementById('deleteMeterId').value = id;
        document.getElementById('deleteMeterLabel').textContent = `${roomCode} — kỳ ${period}`;
        new bootstrap.Modal(document.getElementById('deleteMeterModal')).show();
    };

    // ==================== IMPORT EXCEL CHỈ SỐ ĐIỆN NƯỚC ====================
    const importForm = document.getElementById('importMeterForm');
    const importMonth = document.getElementById('importMonth');
    const importYear = document.getElementById('importYear');
    const importBranch = document.getElementById('importBranchId');
    const importFile = document.getElementById('importMeterFile');
    const importOverwrite = document.getElementById('importOverwrite');
    const importClientErr = document.getElementById('importClientErr');
    const btnDownloadTpl = document.getElementById('btnDownloadMeterTemplate');
    const btnPreviewImport = document.getElementById('btnPreviewImport');
    const previewModalEl = document.getElementById('importPreviewModal');
    const btnConfirmImport = document.getElementById('btnConfirmImport');
    const btnReloadAfterImport = document.getElementById('btnReloadAfterImport');
    let importCommitted = false;

    function syncTemplateLink() {
        if (!btnDownloadTpl || !importMonth || !importYear) return;
        const m = parseInt(importMonth.value || '1', 10);
        const y = parseInt(importYear.value || '2026', 10);
        const bVal = importBranch?.value || '';
        const branchQuery = bVal ? `&branchId=${encodeURIComponent(bVal)}` : '';
        btnDownloadTpl.href = `/Billing/DownloadMeterTemplate?month=${encodeURIComponent(m)}&year=${encodeURIComponent(y)}${branchQuery}`;
        btnDownloadTpl.innerHTML = `<i class="bi bi-download me-1"></i>Tải file mẫu T${m}/${y} (.xlsx)`;
    }

    [importMonth, importYear].forEach(el => el?.addEventListener('input', syncTemplateLink));
    importBranch?.addEventListener('change', syncTemplateLink);
    syncTemplateLink();

    function showImportClientError(msg) {
        if (!importClientErr) return;
        if (!msg) {
            importClientErr.classList.add('d-none');
            importClientErr.textContent = '';
            return;
        }
        importClientErr.textContent = msg;
        importClientErr.classList.remove('d-none');
    }

    function buildImportFormData(dryRun) {
        const fd = new FormData();
        const token = importForm.querySelector('input[name="__RequestVerificationToken"]')?.value;
        if (token) fd.append('__RequestVerificationToken', token);
        fd.append('file', importFile.files[0]);
        fd.append('billingMonth', importMonth.value);
        fd.append('billingYear', importYear.value);
        fd.append('overwriteExisting', importOverwrite?.checked ? 'true' : 'false');
        fd.append('dryRun', dryRun ? 'true' : 'false');
        if (importBranch?.value) fd.append('branchId', importBranch.value);
        return fd;
    }

    function renderImportReport(payload, isCommitted) {
        const data = payload?.data;
        const alertEl = document.getElementById('impSummaryAlert');
        const periodEl = document.getElementById('impModalPeriod');
        const tbody = document.getElementById('impPreviewTableBody');
        const hintEl = document.getElementById('impFooterHint');

        if (!data) {
            alertEl.className = 'alert alert-danger py-2 small mb-3';
            alertEl.textContent = payload?.message || 'Không xử lý được file Excel.';
            tbody.replaceChildren();
            btnConfirmImport.disabled = true;
            return;
        }

        periodEl.textContent = `Kỳ T${data.billingMonth}/${data.billingYear}`;
        document.getElementById('impStatValid').textContent = isCommitted
            ? `${data.createdCount + data.updatedCount}`
            : `${data.validCount}`;
        document.getElementById('impStatWarn').textContent = `${data.warningCount}`;
        document.getElementById('impStatSkip').textContent = `${data.skippedCount}`;
        document.getElementById('impStatError').textContent = `${data.errorCount}`;

        if (isCommitted) {
            alertEl.className = 'alert alert-success py-2 small mb-3';
            alertEl.textContent = payload.message || 'Import dữ liệu thành công.';
            btnConfirmImport.classList.add('d-none');
            btnReloadAfterImport.classList.remove('d-none');
            hintEl.textContent = 'Dữ liệu đã được lưu. Bấm tải lại hoặc đóng cửa sổ để xem bảng lịch sử mới nhất.';
        } else {
            alertEl.className = data.validCount > 0
                ? (data.warningCount > 0 || data.errorCount > 0 ? 'alert alert-warning py-2 small mb-3' : 'alert alert-success py-2 small mb-3')
                : 'alert alert-danger py-2 small mb-3';
            alertEl.textContent = payload.message || 'Đã hoàn tất kiểm tra file.';
            btnConfirmImport.classList.remove('d-none');
            btnReloadAfterImport.classList.add('d-none');
            btnConfirmImport.disabled = data.validCount <= 0;
            btnConfirmImport.innerHTML = `<i class="bi bi-check2-all me-1"></i>Xác nhận lưu ${data.validCount} dòng hợp lệ`;
            hintEl.textContent = data.errorCount > 0
                ? 'Các dòng lỗi hoặc bỏ qua sẽ không được lưu; bạn có thể xác nhận lưu trước các dòng hợp lệ.'
                : 'Kiểm tra lại các con số trước khi xác nhận lưu vào hệ thống.';
        }

        tbody.replaceChildren();
        const rows = Array.isArray(data.rows) ? data.rows : [];
        if (rows.length === 0) {
            const tr = document.createElement('tr');
            const td = document.createElement('td');
            td.colSpan = 6;
            td.className = 'text-center text-muted py-3';
            td.textContent = 'Không có dòng dữ liệu nào.';
            tr.appendChild(td);
            tbody.appendChild(tr);
            return;
        }

        rows.forEach(r => {
            const tr = document.createElement('tr');
            if (r.status === 'ERROR') tr.className = 'table-danger';
            else if (r.hasWarning) tr.className = 'table-warning';

            const tdRow = document.createElement('td');
            tdRow.className = 'text-center text-muted fw-semibold';
            tdRow.textContent = `#${r.rowNumber}`;

            const tdRoom = document.createElement('td');
            const roomStrong = document.createElement('div');
            roomStrong.className = 'fw-semibold';
            roomStrong.textContent = r.roomCode || (r.roomId ? `Phòng #${r.roomId}` : '(Trống)');
            tdRoom.appendChild(roomStrong);
            const metaParts = [r.branchName, r.tenantName].filter(Boolean);
            if (metaParts.length > 0) {
                const sub = document.createElement('div');
                sub.className = 'text-muted';
                sub.style.fontSize = '0.78rem';
                sub.textContent = metaParts.join(' · ');
                tdRoom.appendChild(sub);
            }

            const tdPeriod = document.createElement('td');
            tdPeriod.className = 'text-nowrap';
            tdPeriod.textContent = `${r.billingMonth}/${r.billingYear}`;

            const tdElec = document.createElement('td');
            tdElec.className = 'text-nowrap';
            if (r.electricityOld != null && r.electricityNew != null) {
                tdElec.textContent = `${r.electricityOld} → ${r.electricityNew} `;
                const b = document.createElement('span');
                b.className = 'badge bg-warning text-dark';
                b.textContent = `${r.electricityUsed} kWh`;
                tdElec.appendChild(b);
            } else {
                tdElec.textContent = '-';
            }

            const tdWater = document.createElement('td');
            tdWater.className = 'text-nowrap';
            if (r.waterOld != null && r.waterNew != null) {
                tdWater.textContent = `${r.waterOld} → ${r.waterNew} `;
                const b = document.createElement('span');
                b.className = 'badge bg-info text-dark';
                b.textContent = `${r.waterUsed} m³`;
                tdWater.appendChild(b);
            } else {
                tdWater.textContent = '-';
            }

            const tdStatus = document.createElement('td');
            const badge = document.createElement('span');
            if (r.status === 'VALID') {
                badge.className = r.action === 'UPDATE' ? 'badge bg-primary me-1' : 'badge bg-success me-1';
                badge.textContent = isCommitted
                    ? (r.action === 'UPDATE' ? 'Đã cập nhật' : 'Đã lưu')
                    : (r.action === 'UPDATE' ? 'Cập nhật' : 'Ghi mới');
            } else if (r.status === 'SKIPPED') {
                badge.className = 'badge bg-secondary me-1';
                badge.textContent = 'Bỏ qua';
            } else {
                badge.className = 'badge bg-danger me-1';
                badge.textContent = 'Lỗi';
            }
            tdStatus.appendChild(badge);

            const msgSpan = document.createElement('span');
            msgSpan.textContent = r.message || '';
            tdStatus.appendChild(msgSpan);

            if (r.hasWarning && r.warningMessage) {
                const warnDiv = document.createElement('div');
                warnDiv.className = 'text-warning-emphasis fw-semibold mt-1';
                warnDiv.textContent = `⚠ ${r.warningMessage}`;
                tdStatus.appendChild(warnDiv);
            }

            tr.append(tdRow, tdRoom, tdPeriod, tdElec, tdWater, tdStatus);
            tbody.appendChild(tr);
        });
    }

    if (importForm && importFile) {
        importForm.addEventListener('submit', async e => {
            e.preventDefault();
            showImportClientError('');

            if (!importFile.files || importFile.files.length === 0) {
                showImportClientError('Vui lòng chọn file Excel (.xlsx) hoặc CSV (.csv).');
                return;
            }
            const file = importFile.files[0];
            const lowerName = (file.name || '').toLowerCase();
            if (!lowerName.endsWith('.xlsx') && !lowerName.endsWith('.csv')) {
                showImportClientError('Chỉ hỗ trợ định dạng tệp .xlsx hoặc .csv.');
                return;
            }
            if (file.size > 5 * 1024 * 1024) {
                showImportClientError('Dung lượng file vượt quá giới hạn tối đa 5 MB.');
                return;
            }

            const origHtml = btnPreviewImport.innerHTML;
            btnPreviewImport.disabled = true;
            btnPreviewImport.innerHTML = '<span class="spinner-border spinner-border-sm me-1"></span>Đang đọc &amp; kiểm tra...';

            try {
                importCommitted = false;
                const resp = await fetch('/Billing/ImportMeters', {
                    method: 'POST',
                    body: buildImportFormData(true)
                });
                const payload = await resp.json();
                if (!payload?.data) {
                    showImportClientError(payload?.message || 'Không thể kiểm tra file Excel.');
                    return;
                }
                renderImportReport(payload, false);
                bootstrap.Modal.getOrCreateInstance(previewModalEl).show();
            } catch {
                showImportClientError('Lỗi kết nối máy chủ khi kiểm tra file Excel.');
            } finally {
                btnPreviewImport.disabled = false;
                btnPreviewImport.innerHTML = origHtml;
            }
        });
    }

    if (btnConfirmImport) {
        btnConfirmImport.addEventListener('click', async () => {
            if (!importFile?.files?.length) return;
            const origHtml = btnConfirmImport.innerHTML;
            btnConfirmImport.disabled = true;
            btnConfirmImport.innerHTML = '<span class="spinner-border spinner-border-sm me-1"></span>Đang lưu dữ liệu...';

            try {
                const resp = await fetch('/Billing/ImportMeters', {
                    method: 'POST',
                    body: buildImportFormData(false)
                });
                const payload = await resp.json();
                if (resp.ok && payload?.success) {
                    importCommitted = true;
                    renderImportReport(payload, true);
                } else {
                    renderImportReport(payload, false);
                }
            } catch {
                const alertEl = document.getElementById('impSummaryAlert');
                if (alertEl) {
                    alertEl.className = 'alert alert-danger py-2 small mb-3';
                    alertEl.textContent = 'Lỗi kết nối khi xác nhận lưu dữ liệu. Vui lòng thử lại.';
                }
                btnConfirmImport.disabled = false;
                btnConfirmImport.innerHTML = origHtml;
            }
        });
    }

    if (btnReloadAfterImport) {
        btnReloadAfterImport.addEventListener('click', () => window.location.reload());
    }

    if (previewModalEl) {
        previewModalEl.addEventListener('hidden.bs.modal', () => {
            if (importCommitted) window.location.reload();
        });
    }
})();