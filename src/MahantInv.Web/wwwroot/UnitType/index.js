let unitTypeGridAPI;
function ActionCellRenderer() { }

ActionCellRenderer.prototype.init = function (params) {
    this.params = params;

    this.eGui = document.createElement('span');
    if (Perm.has('UnitType.Delete')) this.eGui.innerHTML = '<button class="btn btn-sm btn-link text-danger" type="button" onclick="Common.DeleteUnitType(this)" data-code="' + params.data.code + '">Delete</button>';
}

ActionCellRenderer.prototype.getGui = function () {
    return this.eGui;
}

var unitTypeGridOptions = {

    // define grid columns
    columnDefs: [
        {
            headerName: 'Code', field: 'code', filter: 'agTextColumnFilter', headerTooltip: 'code'
        },
        {
            headerName: 'Name', field: 'name', filter: 'agTextColumnFilter', headerTooltip: 'Name'
        },
    ],
    rowClassRules: {
        'low-stock': function (params) {
            return params.data.currentStock < params.data.reorderLevel;
        },
    },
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
    pagination: true,
    paginationAutoPageSize: true,
    animateRows: true,
    defaultColGroupDef: {
        marryChildren: true
    },
    getRowId: params => {
        return String(params.data.code);
    },
    suppressContextMenu: true,
    components: {
        actionCellRenderer: ActionCellRenderer
    },
    onGridReady: function (params) {
        unitTypeGridAPI.sizeColumnsToFit();
    },
    overlayLoadingTemplate:
        '<span class="ag-overlay-loading-center">Please wait while Unit Type(s) are loading</span>',
    overlayNoRowsTemplate:
        `<div class="text-center">
                <h5 class="text-center"><b>Unit Type(s) will appear here.</b></h5>
            </div>`
};

class UnitType {
    constructor(Code, Name) {
        this.Code = Common.ParseValue(Code);
        this.Name = Common.ParseValue(Name);
    }
}

class Common {

    static ParseValue(val) {
        if (val == null) return null;
        if (val == '') return null;
        return val.trim();
    }

    static OpenModal(mthis) {
        let code = $(mthis).data('code');
        let target = $(mthis).data('target');
        $('#' + target).modal('show');
    }

    static ApplyAGGrid() {

        var gridDiv = document.querySelector('#unittypedata');
        unitTypeGridAPI = createAppGrid(gridDiv, unitTypeGridOptions);
        fetch(baseUrl + 'api/unittypes')
            .then((response) => response.json())
            .then(data => {
                unitTypeGridAPI.setGridOption("rowData", data);
            })
            .catch(error => {
                unitTypeGridAPI.setGridOption("rowData", []);
            });

    }

    static BindValuesToStorageForm(model) {
        $('#UnitTypeErrorSection').empty();
        $('#Code').val(model.Code);
        $('#Name').val(model.Name);
    }

    static init() {
    }

    static async SaveUnitType(mthis) {
        $('#UnitTypeErrorSection').empty();
        let Code = $('#Code').val();
        let Name = $('#Name').val();
        let unitType = new UnitType(Code, Name);

        var response = await fetch(baseUrl + 'api/unittype/save', {
            method: 'POST',
            body: JSON.stringify(unitType),
            headers: {
                'Content-Type': 'application/json'
            },
        }).then(response => { return response.json() });

        if (response.status > 399 && response.status < 500) {
            if (response != null) {
                var errorHtml = "";
                $.each(response.errors, function (index, element) {
                    errorHtml += element[0] + '<br/>';
                });
                $('#UnitTypeErrorSection').html(errorHtml);
                return;
            }
        }
        if (response.success) {
            toastr.success("Unit Type Saved", '', { positionClass: 'toast-top-center' });
            let target = $(mthis).data('target');
            $('#' + target).modal('hide');
            unitTypeGridAPI.applyTransaction({ add: [response.data] });//addIndex
            let rowNode = unitTypeGridAPI.getRowNode(response.data.code);
            unitTypeGridAPI.flashCells({ rowNodes: [rowNode] });
            return;
        }
        if (response.success == false) {
            var errorHtml = "";
            $.each(response.errors, function (index, element) {
                errorHtml += element + '<br/>';
            });
            $('#UnitTypeErrorSection').html(errorHtml);
        }
    }
}

jQuery(document).ready(function () {
    Common.init();
    Common.ApplyAGGrid();
});
