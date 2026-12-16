let productUsageAPI;
function ActionCellRenderer() { }

ActionCellRenderer.prototype.init = function (params) {
    this.params = params;

    this.eGui = document.createElement('span');
    let btn = '';
    if (Perm.has('Sell.Delete')) btn += ' <a href="#" class="link-danger" onclick="Common.DeleteSell(this)" data-id="' + params.data.id + '" title="Delete"><i class="bi bi-trash3 fs-6"></i></a>';
    this.eGui.innerHTML = btn;
}

ActionCellRenderer.prototype.getGui = function () {
    return this.eGui;
}
const stockClassRules = {
    'low-stock': (params) => params.data.currentStock < params.data.reorderLevel
};
var productUsageGridOptions = {

    // define grid columns
    columnDefs: [
        {
            headerName: 'Product', field: 'productName', tooltipField: 'productName', filter: 'agTextColumnFilter', headerTooltip: 'Product'
        },
        {
            headerName: 'Quantity', field: 'quantity', filter: 'agNumberColumnFilter', headerTooltip: 'Quantity',
            editable: true
        },
        {
            headerName: 'Buyer', field: 'buyer', filter: 'agTextColumnFilter', headerTooltip: 'Buyer'
        },
        {
            headerName: 'Usage Date', field: 'usageDateFormat', filter: 'agDateColumnFilter', headerTooltip: 'Usage Date'
        },
        {
            headerName: 'Note', field: 'note', tooltipField: 'note', filter: 'agTextColumnFilter', headerTooltip: 'Note'
        },
        {
            headerName: '', field: 'id', headerTooltip: 'Action', pinned: 'right', width: 80, suppressSizeToFit: true,
            cellRenderer: 'actionCellRenderer',
        }
    ],
    defaultColDef: {
        editable: false,
        sortable: true,
        resizable: true,
        minWidth: 50,
        // No wrapText/autoHeight: growing rows with paginationAutoPageSize and fit-to-width columns made the
        // scrollbar appear and disappear in a loop (rows grow -> scrollbar -> columns refit -> rows shrink -> ...)
        floatingFilter: true,
    },
    animateRows: true,
    pagination: true,
    paginationAutoPageSize: true,
    defaultColGroupDef: {
        marryChildren: true
    },
    getRowId: params => String(params.data.id),
    suppressContextMenu: true,
    components: {
        actionCellRenderer: ActionCellRenderer
    },
    onCellValueChanged: onCellValueChanged,
    onStateUpdated: onStateUpdated,
    autoSizeStrategy: {
        type: "fitGridWidth",
        defaultMinWidth: 100,
        columnLimits: [
            {
                colId: "productName",
                minWidth: 250,
            },
        ],
    },
    overlayLoadingTemplate:
        '<span class="ag-overlay-loading-center">Please wait while your data is loading</span>',
    overlayNoRowsTemplate:
        `<div class="text-center">
                <h5 class="text-center"><b>Data will appear here.</b></h5>
            </div>`
};
function onCellValueChanged(event) {
    //get the row id
    let id = event.data.id;
    let quantity = event.newValue;
    // Put the old quantity back without firing this handler again (e.g. when there isn't enough stock)
    const revert = () => {
        event.node.data.quantity = event.oldValue;
        productUsageAPI.refreshCells({ rowNodes: [event.node], columns: ['quantity'], force: true });
    };

    //Call the API to update the quantity
    fetch(baseUrl + 'api/product/usage/' + id, {
        method: 'PUT',
        body: quantity,
        headers: {
            'Accept': 'application/json',
            'Content-Type': 'application/json'
        },
    }).then(response => { return response.json() })
        .then(data => {
            if (data.success) {
                toastr.success("Updated", '', { positionClass: 'toast-top-center' });
                warnIfNegativeStock(data.currentStock, event.data.productName);
                //Get the row node by id
                let rowNode = productUsageAPI.getRowNode(String(id));
                productUsageAPI.flashCells({ rowNodes: [rowNode] });
            }
            else {
                revert();
                toastr.error(data.errors || 'Update failed', '', { positionClass: 'toast-top-center' });
            }
        }).catch(error => {
            console.log('err:', error);
            revert();
            toastr.error('Network or server error', '', { positionClass: 'toast-top-center' });
        });
}
function onStateUpdated(event) {
    var state = productUsageAPI.getState();
    localStorage.setItem("612bd1bf907e4d08a2a86799e193ecfb", JSON.stringify(state));
}
class ProductUsageModel {
    constructor(ProductId, Quantity, Buyer, UsageDate) {
        this.ProductId = ProductId;
        this.Quantity = Quantity
        this.Buyer = Buyer;
        this.UsageDate = UsageDate;
    }
}
class Common {

    static ParseValue(val) {
        if (val == null) return null;
        if (val == '') return null;
        return val.trim();
    }

    static OpenModal(mthis) {
        let id = $(mthis).data('id');
        let target = $(mthis).data('target');
        $('#' + target).modal('show');
        if (id == 0) {
            $('#ModalTitle').html('Add Product');
            Common.BindValuesToProductForm(new Product(0, null, null, null, null, null, null, null, null));
        }
        else {
            $('#ModalTitle').html('Edit Product');
            Common.GetProductById(id);
        }
    }
    static ResetGrid(mthis) {
        localStorage.removeItem('612bd1bf907e4d08a2a86799e193ecfb');
        window.location.reload();
    }
    static ApplyAGGrid() {

        var gridDiv = document.querySelector('#usagedata');
        var state = localStorage.getItem("612bd1bf907e4d08a2a86799e193ecfb");
        if (state) {
            productUsageGridOptions.initialState = JSON.parse(state);
        }
        // Changing a sale's quantity in the grid needs Sell.Edit
        if (!Perm.has('Sell.Edit')) productUsageGridOptions.columnDefs.forEach(c => c.editable = false);
        productUsageAPI = createAppGrid(gridDiv, productUsageGridOptions);
        fetch(baseUrl + 'api/usages')
            .then((response) => response.json())
            .then(data => {
                productUsageAPI.setGridOption("rowData", data);
                Common.InitSelect2();
            })
            .catch(error => {
                console.log('err:', error);
                productUsageAPI.setGridOption("rowData", []);
            });

    }

    static init() {
        Common.ProductSearchSelect2();
    }

    static async DeleteSell(mthis) {
        //get confirmation using confirm box
        let isDelete = confirm('Are you sure to delete this record?');

        if (!isDelete) return;

        let id = $(mthis).data('id');
        let response = await fetch(baseUrl + 'api/product/usage/' + id, {
            method: 'DELETE',
            headers: {
                'Accept': 'application/json',
                'Content-Type': 'application/json'
            },
        }).then(response => { return response.json() });
        if (response.success) {
            toastr.success("Deleted", '', { positionClass: 'toast-top-center' });
            //Get the row node by id
            let rowNode = productUsageAPI.getRowNode(String(id));
            //Remove the row node from the grid
            productUsageAPI.applyTransaction({ remove: [rowNode] });
        }
        if (response.success == false) {
            toastr.error(response.errors, '', { positionClass: 'toast-top-center' });
        }
    }

    static async ProductSearchSelect2() {
        let response = await fetch(baseUrl + 'api/product/search', {
            method: 'GET',
            headers: {
                'Accept': 'application/json',
                'Content-Type': 'application/json'
            },
        }).then(response => { return response.json() });

        $('#ProductUsageSelect').prepend('<option selected></option>').select2({
            placeholder: 'Search Product',
            closeOnSelect: true,
            allowClear: true,
            minimumResultsForSearch: 10,
            data: response,
            templateResult: productResult,
            templateSelection: productSelection
        }).on("change", function () { showProductStock($(this).val(), "#UsageStock"); });
    }
    static async InitSelect2() {
        $('#BuyersSelect').select2({
            placeholder: 'Search Buyer',
            closeOnSelect: true,
            tags: true
        });
        $(document).on('select2:open', () => {
            document.querySelector('.select2-search__field').focus();
        });
    }

    static async UseProduct(mthis) {
        let productId = $('#ProductUsageSelect').val();
        let quantity = $('#UsageQuantity').val();
        let Buyer = $('#BuyersSelect').val();
        let UsageDate = $('#UsageDate').val();
        var productUsageModel = new ProductUsageModel(productId, quantity, Buyer, UsageDate);
        var response = await fetch(baseUrl + 'api/product/usage', {
            method: 'POST',
            body: JSON.stringify(productUsageModel),
            headers: {
                'Accept': 'application/json',
                'Content-Type': 'application/json'
            },
        }).then(response => { return response.json() });
        if (response.status > 399 && response.status < 500) {
            if (response != null) {
                var errorHtml = "";
                $.each(response.errors, function (index, element) {
                    errorHtml += element[0] + '.';
                });
                toastr.error(errorHtml, '', { positionClass: 'toast-top-center' });
            }
        }
        if (response.success) {
            toastr.success("Saved", '', { positionClass: 'toast-top-center' });
            warnIfNegativeStock(response.currentStock, response.data.productName);
            productUsageAPI.applyTransaction({ add: [response.data], addIndex: 0 });
            let rowNode = productUsageAPI.getRowNode(String(response.data.id));
            productUsageAPI.flashCells({ rowNodes: [rowNode] });

            $('#ProductUsageSelect').val('').trigger('change');
            $('#UsageQuantity').val('');
            $('#BuyersSelect').val('').trigger('change');
            $('.select2-search__field').focus();
            MyNotification.GetPendingORNotifiedNotifications();
        }
        if (response.success == false) {
            toastr.error(response.errors, '', { positionClass: 'toast-top-center' });
        }
    }

    static async ExportToExcel() {
        exportGridToExcel(productUsageAPI, 'Usages.xlsx', { sheetName: 'Usages' });
    }
}

jQuery(document).ready(function () {
    Common.init();
    Common.ApplyAGGrid();
});
