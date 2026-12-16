let notificationIds = [];
let notificationGridAPI;

var notificationGridAPIOptions = {

    // define grid columns
    columnDefs: [
        {
            headerName: 'Product Name', field: 'productName', filter: 'agTextColumnFilter', headerTooltip: 'Product Name', minWidth:100
        },
        {
            headerName: 'Reorder Level', field: 'reorderLevel', filter: 'agNumberColumnFilter', headerTooltip: 'Reorder Level'
        },
        {
            headerName: 'Current Stock', field: 'currentStock', filter: 'agNumberColumnFilter', headerTooltip: 'Current Stock'
        },
        {
            headerName: 'Title', field: 'title', filter: 'agTextColumnFilter', headerTooltip: 'Title'
        },
        {
            headerName: 'Message', field: 'message', filter: 'agTextColumnFilter', headerTooltip: 'Message', minWidth:200
        },
        {
            headerName: 'Quantity', field: 'quantity', filter: 'agNumberColumnFilter', headerTooltip: 'Quantity'
        },
        {
            headerName: 'Status', field: 'status', filter: 'agTextColumnFilter', headerTooltip: 'Status'
        },
        {
            headerName: 'Created On', field: 'createdAt', headerTooltip: 'Created On', sort: 'desc',
            valueFormatter: params => params.value ? moment(params.value).format('DD-MMM-YYYY hh:mm A') : ''
        },
    ],
    defaultColDef: {
        editable: false,
        sortable: true,
        resizable: true,
        flex: 1,
        minWidth: 50,
        wrapText: true,
        autoHeight: true,
        floatingFilter: false,
    },

    animateRows: true,
    pagination: true,
    paginationPageSize: 200,
    paginationPageSizeSelector: [50, 100, 200, 500],
    getRowId: params => {
        return String(params.data.id);
    },
    overlayLoadingTemplate:
        '<span class="ag-overlay-loading-center">Please wait while your notifications are loading</span>',
    overlayNoRowsTemplate:
        `<div class="text-center">
                <h5 class="text-center"><b>Notification(s) will appear here.</b></h5>
            </div>`
};

class MyNotification {

    static async GetPendingORNotifiedNotifications() {

        fetch(baseUrl + 'api/notification/pendingornotified')
            .then((response) => response.json())
            .then(data => {
                notificationGridAPI.setGridOption("rowData", data.myNotifications);
                notificationIds = [];
                if (data.myNotifications.length != 0) {
                    $.each(data.myNotifications, function (i, v) {
                        if (v.status === 'Pending') {
                            notificationIds.push(v.id);
                        }
                    });
                }
                if (data.pendingNotificationCount > 0) {
                    $('#NotificationPendingCount').removeClass('d-none').text(data.pendingNotificationCount);
                    MyNotification.MarkAsNotified();
                }

            })
            .catch(error => {
                console.log(error);
            });
    }
    static async MarkAsNotified() {
        fetch(baseUrl + 'api/notification/notified', {
            method: 'POST',
            body: JSON.stringify(notificationIds),
            headers: {
                'Content-Type': 'application/json'
            },
        })
            .then((response) => response.json())
            .then(data => {

            })
            .catch(error => {
                console.log(error);
            });

    }
    static ViewNotificationModal() {
        $('#NotificationModal').modal('show');
    }
    static async DeleteBeforeDate(mthis) {
        const date = $('#NotificationDeleteBeforeDate').val();
        if (!date) {
            toastr.warning("Please select a date.", '', { positionClass: 'toast-top-center' });
            return;
        }
        const displayDate = moment(date).format('DD-MMM-YYYY');
        if (!confirm(`Are you sure you want to permanently delete ALL notifications created before ${displayDate}?\n\nThis action cannot be undone.`)) {
            return;
        }

        $(mthis).prop('disabled', true);
        try {
            const response = await fetch(baseUrl + 'api/notification/deletebefore?date=' + encodeURIComponent(date), { method: 'DELETE' });
            const data = await response.json().catch(() => ({}));
            if (response.ok && data.success) {
                toastr.success(`${data.deletedCount} notification(s) deleted.`, '', { positionClass: 'toast-top-center' });
                $('#NotificationDeleteBeforeDate').val('');
                await MyNotification.GetPendingORNotifiedNotifications();
            }
            else {
                toastr.error((data.errors && data.errors.join(', ')) || "Delete failed", '', { positionClass: 'toast-top-center' });
            }
        }
        catch (error) {
            console.log(error);
            toastr.error("Network or server error", '', { positionClass: 'toast-top-center' });
        }
        finally {
            $(mthis).prop('disabled', false);
        }
    }

    static NotificationSearch(mthis) {
        var search = $(mthis).val();
        notificationGridAPI.setGridOption(
            "quickFilterText",
            search,
        );
    }
    static init() {
        MyNotification.ApplyAGGrid();
        MyNotification.GetPendingORNotifiedNotifications();
    }

    static ApplyAGGrid() {
        var gridDiv = document.querySelector('#notificationgrid');
        notificationGridAPI = createAppGrid(gridDiv, notificationGridAPIOptions);
        notificationGridAPI.setGridOption("rowData", []);
    }
}

jQuery(document).ready(function () {
    MyNotification.init();
});
