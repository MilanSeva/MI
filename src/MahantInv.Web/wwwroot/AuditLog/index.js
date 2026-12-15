// Audit Log page: newest first, loaded 100 rows at a time from api/auditlogs with the filters above the grid
let auditGridAPI;

const AUDIT_ACTION_LABELS = {
    Created: 'Created', Updated: 'Updated', Deleted: 'Deleted',
    SignedIn: 'Signed in', SignInFailed: 'Sign-in failed', SignInBlocked: 'Sign-in blocked', SignedOut: 'Signed out',
    MfaEnabled: 'MFA set up', PasswordChanged: 'Password changed',
    UserCreated: 'User created', PasswordReset: 'Password reset', MfaReset: 'MFA reset',
    StatusChanged: 'Status changed', RoleChanged: 'Role changed', PermissionsChanged: 'Permissions changed'
};
const AUDIT_CATEGORY_LABELS = { Data: 'Data', Security: 'Sign-in', UserManagement: 'User management' };
// Bootstrap badge colour per action, so failures and deletes stand out
const AUDIT_ACTION_BADGE = {
    Created: 'bg-success', Updated: 'bg-primary', Deleted: 'bg-danger',
    SignInFailed: 'bg-warning text-dark', SignInBlocked: 'bg-danger'
};

// "User: alice" for entries about a user, "Product #12" for other records
function recordLabel(d) {
    if (!d || !d.entityLabel) return "";
    if (d.entityName) return d.entityLabel + ": " + d.entityName;
    return d.entityLabel + (d.entityId ? " #" + d.entityId : "");
}

function formatLocal(isoUtc) {
    return isoUtc ? moment.utc(isoUtc).local().format('DD-MMM-YYYY hh:mm:ss A') : '';
}

function ActionBadgeRenderer() { }
ActionBadgeRenderer.prototype.init = function (params) {
    this.eGui = document.createElement('span');
    if (!params.value) return;
    this.eGui.className = 'badge ' + (AUDIT_ACTION_BADGE[params.value] || 'bg-secondary');
    this.eGui.textContent = AUDIT_ACTION_LABELS[params.value] || params.value;
};
ActionBadgeRenderer.prototype.getGui = function () { return this.eGui; };

function DetailLinkRenderer() { }
DetailLinkRenderer.prototype.init = function (params) {
    this.eGui = document.createElement('span');
    if (!params.data) return;
    const link = document.createElement('a');
    link.href = '#';
    link.className = 'link-info';
    link.title = 'Details';
    link.innerHTML = '<i class="bi bi-info-circle"></i>';
    link.addEventListener('click', e => { e.preventDefault(); AuditLog.OpenDetail(params.data.id); });
    this.eGui.appendChild(link);
};
DetailLinkRenderer.prototype.getGui = function () { return this.eGui; };

const auditGridOptions = {
    rowModelType: 'infinite',
    cacheBlockSize: 100,
    maxBlocksInCache: 20,
    columnDefs: [
        { headerName: 'When', field: 'timestamp', valueFormatter: p => formatLocal(p.value), minWidth: 170, maxWidth: 200, sortable: true, sort: 'desc' },
        { headerName: 'User', field: 'userName', minWidth: 110, maxWidth: 170 },
        { headerName: 'Type', field: 'category', valueFormatter: p => AUDIT_CATEGORY_LABELS[p.value] || p.value || '', minWidth: 100, maxWidth: 150 },
        { headerName: 'Action', field: 'action', cellRenderer: 'actionBadgeRenderer', minWidth: 120, maxWidth: 160 },
        { headerName: 'Record', field: 'entityLabel', valueGetter: p => recordLabel(p.data), tooltipValueGetter: p => p.data && p.data.entityName ? 'Id: ' + p.data.entityId : null, minWidth: 120, maxWidth: 200 },
        { headerName: 'Summary', field: 'summary', flex: 2, minWidth: 250, tooltipField: 'summary' },
        { headerName: 'IP', field: 'ipAddress', minWidth: 100, maxWidth: 140 },
        { headerName: '', field: 'id', cellRenderer: 'detailLinkRenderer', width: 50, maxWidth: 50, pinned: 'right' }
    ],
    defaultColDef: { sortable: false, resizable: true, flex: 1, minWidth: 60 },
    components: { actionBadgeRenderer: ActionBadgeRenderer, detailLinkRenderer: DetailLinkRenderer },
    getRowId: p => String(p.data.id),
    onRowDoubleClicked: p => p.data && AuditLog.OpenDetail(p.data.id),
    suppressContextMenu: true,
    overlayNoRowsTemplate: '<div class="text-center"><h5><b>No audit entries match these filters.</b></h5></div>'
};

class AuditLog {
    static current = null;

    static Params(startRow, endRow, sortModel) {
        const p = new URLSearchParams();
        const from = $('#AuditFrom').val(), to = $('#AuditTo').val();
        // Dates are the user's local days: send local midnight with its offset; "To" includes the whole day
        if (from) p.set('from', moment(from, 'YYYY-MM-DD').startOf('day').format());
        if (to) p.set('to', moment(to, 'YYYY-MM-DD').add(1, 'day').startOf('day').format());
        [['userName', '#AuditUser'], ['category', '#AuditCategory'], ['action', '#AuditAction'], ['entityType', '#AuditEntity'], ['search', '#AuditSearch']]
            .forEach(([name, sel]) => { const v = ($(sel).val() || '').trim(); if (v) p.set(name, v); });
        if (AuditLog.entityId) p.set('entityId', AuditLog.entityId);
        p.set('skip', startRow);
        p.set('take', endRow - startRow);
        const sort = (sortModel || []).find(s => s.colId === 'timestamp');
        if (sort && sort.sort === 'asc') p.set('ascending', 'true');
        return p.toString();
    }

    static Datasource() {
        return {
            getRows: async (params) => {
                try {
                    const response = await fetch(baseUrl + 'api/auditlogs?' + AuditLog.Params(params.startRow, params.endRow, params.sortModel));
                    if (!response.ok) throw new Error('HTTP ' + response.status);
                    const data = await response.json();
                    $('#AuditTotal').text(data.total.toLocaleString() + (data.total === 1 ? ' entry' : ' entries'));
                    params.successCallback(data.items, data.total);
                    if (data.total === 0) auditGridAPI.showNoRowsOverlay(); else auditGridAPI.hideOverlay();
                } catch (e) {
                    console.log('err:', e);
                    params.failCallback();
                    toastr.error('Could not load the audit log', '', { positionClass: 'toast-top-center' });
                }
            }
        };
    }

    static async LoadFilters() {
        try {
            const response = await fetch(baseUrl + 'api/auditlogs/filters');
            const data = await response.json();
            const fill = (sel, items, label) => {
                const select = $(sel);
                items.forEach(i => select.append($('<option>').val(i.value ?? i).text(label ? label(i) : (i.label ?? i))));
            };
            fill('#AuditUser', data.users);
            fill('#AuditCategory', data.categories, c => AUDIT_CATEGORY_LABELS[c] || c);
            fill('#AuditAction', data.actions, a => AUDIT_ACTION_LABELS[a] || a);
            fill('#AuditEntity', data.entityTypes);
        } catch (e) {
            console.log('err:', e);
        }
    }

    static Apply() {
        AuditLog.entityId = null; // "History of this record" is cleared by any manual filter
        auditGridAPI.setGridOption('datasource', AuditLog.Datasource());
    }

    static Reset() {
        $('#AuditFrom').val(moment().subtract(6, 'days').format('YYYY-MM-DD'));
        $('#AuditTo').val(moment().format('YYYY-MM-DD'));
        $('#AuditUser, #AuditCategory, #AuditAction, #AuditEntity, #AuditSearch').val('');
        AuditLog.Apply();
    }

    static async OpenDetail(id) {
        try {
            const response = await fetch(baseUrl + 'api/auditlogs/' + encodeURIComponent(id));
            if (!response.ok) throw new Error('HTTP ' + response.status);
            const d = await response.json();
            AuditLog.current = d;

            $('#AuditDetailTitle').text(d.summary);
            $('#AuditDetailWhen').text(formatLocal(d.timestamp));
            $('#AuditDetailWho').text(d.userName || '—');
            $('#AuditDetailWhat').text((AUDIT_CATEGORY_LABELS[d.category] || d.category) + ' · ' + (AUDIT_ACTION_LABELS[d.action] || d.action));
            $('#AuditDetailRecord').text(recordLabel(d) || '—');
            $('#AuditDetailIp').text(d.ipAddress || '—');

            const body = $('#AuditChanges tbody').empty();
            (d.changes || []).forEach(c => body.append($('<tr>')
                .append($('<td>').text(c.field))
                .append($('<td class="old">').text(c.old ?? ''))
                .append($('<td class="new">').text(c.new ?? ''))));
            $('#AuditChangesSection').toggle((d.changes || []).length > 0);

            const related = $('#AuditRelated').empty();
            (d.related || []).forEach(r => {
                const link = $('<a href="#" class="link-info">').text(r.summary).on('click', e => { e.preventDefault(); AuditLog.OpenDetail(r.id); });
                related.append($('<li>').append(link));
            });
            $('#AuditRelatedSection').toggle((d.related || []).length > 0);
            $('#AuditRecordHistoryBtn').toggle(!!(d.entityType && d.entityId));

            $('#AuditDetail').modal('show');
        } catch (e) {
            console.log('err:', e);
            toastr.error('Could not load the entry', '', { positionClass: 'toast-top-center' });
        }
    }

    // Every entry for the record shown in the detail, any date
    static ShowRecordHistory() {
        const d = AuditLog.current;
        if (!d || !d.entityType || !d.entityId) return;
        $('#AuditDetail').modal('hide');
        $('#AuditFrom, #AuditTo, #AuditUser, #AuditCategory, #AuditAction, #AuditSearch').val('');
        $('#AuditEntity').val(d.entityType);
        AuditLog.entityId = d.entityId;
        $('#AuditTotal').text('');
        auditGridAPI.setGridOption('datasource', AuditLog.Datasource());
        toastr.info('Showing the full history of ' + recordLabel(d) + '. Apply or reset to go back.', '', { positionClass: 'toast-top-center' });
    }

    static init() {
        $('#auditgrid').height(($(window).innerHeight() - 150) - 110);
        $('#AuditFrom').val(moment().subtract(6, 'days').format('YYYY-MM-DD'));
        $('#AuditTo').val(moment().format('YYYY-MM-DD'));
        $('#AuditSearch').on('keydown', e => { if (e.key === 'Enter') AuditLog.Apply(); });

        auditGridAPI = agGrid.createGrid(document.querySelector('#auditgrid'), auditGridOptions);
        auditGridAPI.setGridOption('theme', agGrid.themeQuartz.withParams({
            backgroundColor: '#1e2838',
            foregroundColor: '#FFFFFFCC',
            browserColorScheme: 'dark',
        }, 'dark-red'));
        document.body.dataset.agThemeMode = 'dark-red';

        AuditLog.LoadFilters();
        AuditLog.Apply();
    }
}
AuditLog.entityId = null;

jQuery(document).ready(function () {
    AuditLog.init();
});
