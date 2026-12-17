(() => {
    const roomSel = document.getElementById('recordRoomId');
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
})();