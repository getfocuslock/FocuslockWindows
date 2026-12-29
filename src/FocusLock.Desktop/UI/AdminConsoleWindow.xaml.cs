using System;
using System.Threading.Tasks;
using System.Windows;
using FocusLock.Desktop.Core;

namespace FocusLock.Desktop.UI
{
    public partial class AdminConsoleWindow : Window
    {
        public AdminConsoleWindow()
        {
            InitializeComponent();
            CouponCodeBox.Text = FirebaseCloudClient.GenerateSecureCode("FL");
            InviteCodeBox.Text = FirebaseCloudClient.GenerateSecureCode("ADM");
            Loaded += async (s, e) => await RefreshAsync();
        }

        private async void OnRefreshClick(object sender, RoutedEventArgs e) => await RefreshAsync();

        private async Task RefreshAsync()
        {
            var role = await FirebaseCloudClient.SyncEntitlementAndRoleAsync();
            if (role != AdminAccessRole.Owner && role != AdminAccessRole.SubAdmin)
            {
                MessageBox.Show("Access denied by server security rules.", "Access Denied", MessageBoxButton.OK, MessageBoxImage.Error);
                Close();
                return;
            }

            bool isOwner = role == AdminAccessRole.Owner;
            HeaderTitle.Text = isOwner ? "FocusLock Owner Console" : "Sub-Admin Coupon Studio";
            HeaderSubtitle.Text = $"Verified {role} • {LocalStore.Current.CloudEmail}";
            InvitesTab.Visibility = isOwner ? Visibility.Visible : Visibility.Collapsed;
            SubAdminsTab.Visibility = isOwner ? Visibility.Visible : Visibility.Collapsed;

            CouponsList.Items.Clear();
            var coupons = await FirebaseCloudClient.FetchCouponsAsync();
            foreach (var c in coupons)
            {
                string st = c.Used ? $"USED by {c.UsedByEmail}" : (c.Active ? "UNUSED" : "DISABLED");
                CouponsList.Items.Add($"{c.Code}  |  {c.PlanType} ({c.DurationDays}d)  |  {st}  |  {c.Note}");
            }

            if (isOwner)
            {
                SubAdminsList.Items.Clear();
                var admins = await FirebaseCloudClient.FetchSubAdminsAsync();
                foreach (var a in admins)
                {
                    SubAdminsList.Items.Add($"{a.DisplayName} ({a.Email})  |  {(a.Active ? "ACTIVE" : "PAUSED")}  |  Credits: {a.Credits}  |  Created: {a.CouponsCreatedCount}");
                }
            }
        }

        private void ShowStatus(string text)
        {
            StatusBannerText.Text = text;
            StatusBanner.Visibility = Visibility.Visible;
        }

        private void OnRandomCouponClick(object sender, RoutedEventArgs e) => CouponCodeBox.Text = FirebaseCloudClient.GenerateSecureCode("FL");
        private void OnRandomInviteClick(object sender, RoutedEventArgs e) => InviteCodeBox.Text = FirebaseCloudClient.GenerateSecureCode("ADM");

        private async void OnCreateCouponClick(object sender, RoutedEventArgs e)
        {
            string code = (CouponCodeBox.Text ?? "").Trim().ToUpperInvariant();
            int days = int.TryParse(CouponDaysBox.Text, out int d) ? Math.Max(0, d) : 30;
            var res = await FirebaseCloudClient.OwnerCreateCouponAsync(code, days, CouponNoteBox.Text);
            ShowStatus(res.Message);
            if (res.Ok)
            {
                Clipboard.SetText(code);
                CouponCodeBox.Text = FirebaseCloudClient.GenerateSecureCode("FL");
                await RefreshAsync();
            }
        }

        private async void OnCreateInviteClick(object sender, RoutedEventArgs e)
        {
            string code = (InviteCodeBox.Text ?? "").Trim().ToUpperInvariant();
            int credits = int.TryParse(InviteCreditsBox.Text, out int c) ? Math.Max(1, c) : 5;
            var res = await FirebaseCloudClient.OwnerCreateAdminInviteAsync(code, credits, InviteNoteBox.Text);
            ShowStatus(res.Message);
            if (res.Ok)
            {
                Clipboard.SetText(code);
                InviteCodeBox.Text = FirebaseCloudClient.GenerateSecureCode("ADM");
                await RefreshAsync();
            }
        }
    }
}
