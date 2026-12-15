let usersAPI;

const toastOptions = { positionClass: 'toast-top-center' };

// Sends JSON to the users API and returns { ok, status, data }
async function callUserApi(url, method, body) {
    const response = await fetch(baseUrl + url, {
        method: method,
        body: body === undefined ? undefined : JSON.stringify(body),
        headers: { 'Accept': 'application/json', 'Content-Type': 'application/json' },
    });
    let data = null;
    try { data = await response.json(); } catch (e) { /* empty body */ }
    return { ok: response.ok, status: response.status, data: data };
}

// Turns any error shape the API returns into a list of messages
function errorMessages(result) {
    const data = result.data;
    if (result.status === 401 || result.status === 403) return ['You do not have permission to do this.'];
    if (!data) return ['Unexpected error'];
    if (Array.isArray(data.errors)) return data.errors.map(e => Array.isArray(e) ? e[0] : e);
    if (data.errors && typeof data.errors === 'object') return Object.values(data.errors).flat(); // ASP.NET validation problem
    if (data.title) return [data.title];
    return ['Unexpected error'];
}

function showErrors(sectionId, messages) {
    const section = $('#' + sectionId).empty();
    messages.forEach(m => section.append($('<div>').text(m)));
}

function ActionCellRenderer() { }
ActionCellRenderer.prototype.init = function (params) {
    this.eGui = document.createElement('span');
    const manageBtn = document.createElement('button');
    manageBtn.className = 'btn btn-sm btn-link';
    manageBtn.type = 'button';
    manageBtn.textContent = 'Manage';
    manageBtn.addEventListener('click', () => Manage.Open(params.data.id));
    this.eGui.appendChild(manageBtn);
};
ActionCellRenderer.prototype.getGui = function () {
    return this.eGui;
};

function StatusCellRenderer() { }
StatusCellRenderer.prototype.init = function (params) {
    this.eGui = document.createElement('span');
    this.eGui.className = 'badge ' + (params.value === 'Active' ? 'bg-success' : 'bg-secondary');
    this.eGui.textContent = params.value;
};
StatusCellRenderer.prototype.getGui = function () {
    return this.eGui;
};

var userGridOptions = {
    columnDefs: [
        { headerName: 'User Name', field: 'userName', filter: 'agTextColumnFilter', headerTooltip: 'User Name' },
        { headerName: 'Email', field: 'email', filter: 'agTextColumnFilter', headerTooltip: 'Email' },
        { headerName: 'Role', field: 'role', filter: 'agTextColumnFilter', headerTooltip: 'Role' },
        { headerName: 'Status', field: 'status', filter: 'agTextColumnFilter', headerTooltip: 'Status', cellRenderer: 'statusCellRenderer' },
        { headerName: 'Is MFA Enabled?', field: 'isMfaEnabled', filter: 'agTextColumnFilter', headerTooltip: 'Is MFA Enabled?' },
        { headerName: '', headerTooltip: 'Action', pinned: 'right', suppressSizeToFit: true, width: 110, cellRenderer: 'actionCellRenderer' }
    ],
    defaultColDef: {
        editable: false,
        sortable: true,
        resizable: true,
        flex: 1,
        minWidth: 50,
        wrapText: true,
        autoHeight: true,
        floatingFilter: true,
    },
    animateRows: true,
    pagination: true,
    paginationAutoPageSize: true,
    getRowId: params => params.data.id,
    suppressContextMenu: true,
    components: {
        actionCellRenderer: ActionCellRenderer,
        statusCellRenderer: StatusCellRenderer
    },
    onGridReady: function () {
        usersAPI.sizeColumnsToFit();
    },
    overlayLoadingTemplate:
        '<span class="ag-overlay-loading-center">Please wait while your data are loading</span>',
    overlayNoRowsTemplate:
        `<div class="text-center">
                <h5 class="text-center"><b>Data will be appear here.</b></h5>
            </div>`
};

class AddUserDto {
    constructor(UserName, Email, Role, Password, ConfirmPassword) {
        this.UserName = UserName;
        this.Email = Email;
        this.Role = Role;
        this.Password = Password;
        this.ConfirmPassword = ConfirmPassword;
    }
}

class Common {
    static calcDataTableHeight(decreaseTableHeight) {
        return ($(window).innerHeight() - 150) - decreaseTableHeight;
    }

    static BindValuesToUserForm(user) {
        $('#UserName').val(user.UserName);
        $('#Email').val(user.Email);
        $('#Role').val(user.Role || '');
        $('#Password').val(user.Password);
        $('#ConfirmPassword').val(user.ConfirmPassword);
    }

    static OpenModal(mthis) {
        let target = $(mthis).data('target');
        $('#AddUserErrorSection').empty();
        Common.BindValuesToUserForm(new AddUserDto(null, null, null, null, null));
        $('#' + target).modal('show');
    }

    static ApplyAGGrid() {
        var gridDiv = document.querySelector('#usergrid');
        usersAPI = new agGrid.createGrid(gridDiv, userGridOptions);
        usersAPI.setGridOption("theme", agGrid.themeQuartz
            .withParams(
                {
                    backgroundColor: "#1e2838",
                    foregroundColor: "#FFFFFFCC",
                    browserColorScheme: "dark",
                },
                "dark-red",
            ));
        document.body.dataset.agThemeMode = "dark-red";
        Common.LoadDataInGrid();
    }

    static LoadDataInGrid() {
        fetch(baseUrl + 'api/user/all')
            .then((response) => response.json())
            .then(data => usersAPI.setGridOption("rowData", data))
            .catch(error => {
                console.log('err:', error);
                usersAPI.setGridOption("rowData", []);
            });
    }

    static async SaveUser(mthis) {
        $('#AddUserErrorSection').empty();
        let user = new AddUserDto(
            $('#UserName').val(),
            $('#Email').val(),
            $('#Role option:selected').val(),
            $('#Password').val(),
            $('#ConfirmPassword').val());

        const result = await callUserApi('api/user/save', 'POST', user);
        if (result.ok && result.data && result.data.success) {
            toastr.success("User Saved", '', toastOptions);
            $('#' + $(mthis).data('target')).modal('hide');
            Common.LoadDataInGrid();
            return;
        }
        showErrors('AddUserErrorSection', errorMessages(result));
    }

    static init() {
        $('#usergrid').height(Common.calcDataTableHeight(27));
    }
}

// The "Manage user" modal: role, status, MFA, password and permissions of one user
class Manage {
    static user = null;
    static catalog = null; // { actions, permissions: [{code, module, action, description}], roles: { roleName: [codes] } }

    static async LoadCatalog() {
        if (Manage.catalog) return Manage.catalog;
        const result = await callUserApi('api/user/permissions/catalog', 'GET');
        if (!result.ok) throw new Error('Could not load permissions');
        Manage.catalog = result.data;
        return Manage.catalog;
    }

    static async Open(userId) {
        $('#ManageUserErrorSection').empty();
        $('#ManageNewPassword, #ManageConfirmPassword').val('');
        bootstrap.Tab.getOrCreateInstance(document.querySelector('[data-bs-target="#ManageAccountTab"]')).show();
        try {
            if (!Manage.catalog) {
                await Manage.LoadCatalog();
                Manage.BuildMatrix();
            }
            await Manage.Reload(userId);
            $('#ManageUser').modal('show');
        } catch (e) {
            console.log('err:', e);
            toastr.error("Could not load the user", '', toastOptions);
        }
    }

    static async Reload(userId) {
        const result = await callUserApi('api/user/' + encodeURIComponent(userId), 'GET');
        if (!result.ok) throw new Error(errorMessages(result).join(', '));
        Manage.user = result.data;
        Manage.Render();
    }

    static Render() {
        const u = Manage.user;
        $('#ManageUserName').text(u.userName);
        $('#ManageEmail').val(u.email);
        $('#ManageRole').val(u.role);

        $('#ManageStatusBadge').attr('class', 'badge ' + (u.isActive ? 'bg-success' : 'bg-secondary')).text(u.isActive ? 'Active' : 'Inactive');
        $('#ManageStatusBtn')
            .attr('class', 'btn btn-sm ' + (u.isActive ? 'btn-outline-danger' : 'btn-outline-success'))
            .text(u.isActive ? 'Deactivate' : 'Activate')
            .prop('disabled', u.isSelf && u.isActive)
            .attr('title', u.isSelf && u.isActive ? 'You cannot deactivate your own account' : '');
        $('#ManageMfaBadge').attr('class', 'badge ' + (u.isMfaEnabled ? 'bg-success' : 'bg-secondary')).text(u.isMfaEnabled ? 'Enabled' : 'Not set up');

        $('#ManageAdminNote').toggleClass('d-none', !u.isAdmin);
        $('#PermissionMatrix input[type=checkbox]').prop('disabled', u.isAdmin);
        $('.perm-tool').prop('disabled', u.isAdmin);
        Manage.SetChecked(u.permissions);
    }

    // One row per module, one column per action; actions a module does not have stay empty
    static BuildMatrix() {
        const cat = Manage.catalog;
        const modules = [];
        cat.permissions.forEach(p => { if (modules.indexOf(p.module) === -1) modules.push(p.module); });

        const head = $('<tr>').append($('<th>').text('Screen'));
        cat.actions.forEach(a => head.append($('<th class="text-center">').text(a)));
        head.append($('<th class="text-center">').text('All'));
        $('#PermissionMatrix thead').empty().append(head);

        const body = $('#PermissionMatrix tbody').empty();
        modules.forEach(m => {
            const row = $('<tr>').append($('<td class="module-name">').text(m));
            cat.actions.forEach(a => {
                const p = cat.permissions.find(x => x.module === m && x.action === a);
                const cell = $('<td class="perm-cell">');
                if (p) {
                    cell.append($('<input type="checkbox" class="form-check-input perm-box">')
                        .attr('data-code', p.code).attr('data-module', m).attr('title', p.description));
                }
                row.append(cell);
            });
            const all = $('<input type="checkbox" class="form-check-input module-all">').attr('data-module', m).attr('title', 'Every action on ' + m);
            all.on('change', function () {
                $('#PermissionMatrix .perm-box[data-module="' + m + '"]').prop('checked', this.checked);
            });
            row.append($('<td class="perm-cell">').append(all));
            body.append(row);
        });
        body.on('change', '.perm-box', Manage.SyncModuleAll);
    }

    static SyncModuleAll() {
        $('#PermissionMatrix .module-all').each(function () {
            const boxes = $('#PermissionMatrix .perm-box[data-module="' + $(this).data('module') + '"]');
            $(this).prop('checked', boxes.length > 0 && boxes.filter(':checked').length === boxes.length);
        });
    }

    static SetChecked(codes) {
        $('#PermissionMatrix .perm-box').each(function () {
            $(this).prop('checked', codes.indexOf($(this).data('code')) !== -1);
        });
        Manage.SyncModuleAll();
    }

    static SetAll(checked) {
        $('#PermissionMatrix .perm-box').prop('checked', checked);
        Manage.SyncModuleAll();
    }

    static UseRoleDefaults() {
        const role = Manage.user.role;
        Manage.SetChecked((Manage.catalog.roles && Manage.catalog.roles[role]) || []);
        toastr.info('Ticked the defaults of ' + role + '. Save to apply.', '', toastOptions);
    }

    // Runs an action, shows its errors in the modal, then reloads the user and the grid
    static async Run(url, method, body, successMessage) {
        $('#ManageUserErrorSection').empty();
        const result = await callUserApi(url, method, body);
        if (result.ok && result.data && result.data.success) {
            toastr.success(successMessage, '', toastOptions);
            await Manage.Reload(Manage.user.id);
            Common.LoadDataInGrid();
            return true;
        }
        showErrors('ManageUserErrorSection', errorMessages(result));
        return false;
    }

    static async SaveRole() {
        const role = $('#ManageRole').val();
        if (role === Manage.user.role && !$('#ManageApplyRoleDefaults').is(':checked')) return;
        if (!confirm('Change the role of ' + Manage.user.userName + ' to ' + role + '?')) return;
        await Manage.Run('api/user/' + encodeURIComponent(Manage.user.id) + '/role', 'POST',
            { Role: role, ApplyRoleDefaults: $('#ManageApplyRoleDefaults').is(':checked') }, 'Role changed');
    }

    static async ToggleStatus() {
        const activate = !Manage.user.isActive;
        if (!confirm((activate ? 'Activate ' : 'Deactivate ') + Manage.user.userName + '?')) return;
        await Manage.Run('api/user/' + encodeURIComponent(Manage.user.id) + '/status', 'POST',
            { IsActive: activate }, activate ? 'User activated' : 'User deactivated');
    }

    static async ResetMfa() {
        if (!confirm('Reset MFA for ' + Manage.user.userName + '? They will set up the authenticator again at next sign-in.')) return;
        await Manage.Run('api/user/resetmfa/' + encodeURIComponent(Manage.user.id), 'POST', undefined, 'MFA reset');
    }

    static async SavePassword() {
        const ok = await Manage.Run('api/user/' + encodeURIComponent(Manage.user.id) + '/password', 'POST',
            { NewPassword: $('#ManageNewPassword').val(), ConfirmPassword: $('#ManageConfirmPassword').val() }, 'Password changed');
        if (ok) $('#ManageNewPassword, #ManageConfirmPassword').val('');
    }

    static async SavePermissions() {
        const codes = $('#PermissionMatrix .perm-box:checked').map(function () { return $(this).data('code'); }).get();
        await Manage.Run('api/user/' + encodeURIComponent(Manage.user.id) + '/permissions', 'PUT',
            { Permissions: codes }, 'Permissions saved');
    }
}

jQuery(document).ready(function () {
    Common.init();
    Common.ApplyAGGrid();
});
