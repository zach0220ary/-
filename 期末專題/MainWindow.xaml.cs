
using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;
using LiveChartsCore;
using LiveChartsCore.SkiaSharpView;

namespace TaiwanAirQuality
{
    public partial class MainWindow : Window
    {
        private static readonly HttpClient client = new HttpClient();

        // 政府開放資料：環境部 AQI
        private const string ApiUrl =
            "https://data.moenv.gov.tw/api/v2/aqx_p_432?api_key=b7df779e-71a6-4148-8379-5afbd441d803&format=JSON&limit=1000&sort=ImportDate%20desc";

        private ObservableCollection<AirQuality> allData =
            new ObservableCollection<AirQuality>();

        public ObservableCollection<ISeries> Series { get; set; } =
            new ObservableCollection<ISeries>();

        public Axis[] XAxes { get; set; } =
            new Axis[] { new Axis() };

        public Axis[] YAxes { get; set; } =
            new Axis[] { new Axis() };

        private DispatcherTimer? timer;

        public MainWindow()
        {
            InitializeComponent();

            DataContext = this;

            AirDataGrid.ItemsSource = allData;

            Loaded += async (s, e) =>
            {
                await LoadData();

                // 每 60 分鐘自動更新
                timer = new DispatcherTimer();
                timer.Interval = TimeSpan.FromMinutes(60);

                timer.Tick += async (sender, args) =>
                {
                    await LoadData();
                };

                timer.Start();
            };
        }

        // 讀取政府 API 資料
        private async System.Threading.Tasks.Task LoadData()
        {
            try
            {
                StatusText.Text = "正在取得政府開放資料...";

                HttpResponseMessage response =
                    await client.GetAsync(ApiUrl);

                response.EnsureSuccessStatusCode();

                string json =
                    await response.Content.ReadAsStringAsync();

                var options = new JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = true
                };

                var records =
                    JsonSerializer.Deserialize<
                        System.Collections.Generic.List<AirQuality>
                    >(json, options);

                if (records == null)
                {
                    StatusText.Text = "目前沒有取得資料。";
                    return;
                }

                allData.Clear();

                foreach (var item in records)
                {
                    allData.Add(item);
                }

                // 顯示全部資料
                AirDataGrid.ItemsSource = allData;

                // 更新圖表
                UpdateChart();

                StatusText.Text =
                    $"資料載入成功！共取得 {allData.Count} 筆測站資料。 " +
                    $"最後更新時間：{DateTime.Now:yyyy/MM/dd HH:mm:ss}";
            }
            catch (Exception ex)
            {
                StatusText.Text = "資料讀取失敗：" + ex.Message;

                MessageBox.Show(
                    "無法取得政府開放資料。\n\n" + ex.Message,
                    "錯誤",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
        }

        // 更新 AQI 排名圖表
        private void UpdateChart()
        {
            var topData = allData
                .Where(x => x.AQIValue >= 0)
                .OrderByDescending(x => x.AQIValue)
                .Take(10)
                .ToList();

            Series.Clear();

            Series.Add(
                new ColumnSeries<double>
                {
                    Name = "AQI",
                    Values = topData.Select(x => x.AQIValue).ToArray()
                });

            XAxes = new Axis[]
            {
                new Axis
                {
                    Labels = topData
                        .Select(x => x.SiteName)
                        .ToArray(),

                    LabelsRotation = 15
                }
            };

            YAxes = new Axis[]
            {
                new Axis
                {
                    Name = "AQI 指數",
                    MinLimit = 0
                }
            };

            // 通知圖表重新讀取資料
            DataContext = null;
            DataContext = this;
        }

        // 搜尋
        private void Search_Click(object sender, RoutedEventArgs e)
        {
            string keyword = SearchBox.Text.Trim();

            if (string.IsNullOrWhiteSpace(keyword))
            {
                ShowAll_Click(sender, e);
                return;
            }

            var result = allData
                .Where(x =>
                    x.SiteName.Contains(keyword,
                        StringComparison.OrdinalIgnoreCase)
                    ||
                    x.County.Contains(keyword,
                        StringComparison.OrdinalIgnoreCase))
                .ToList();

            AirDataGrid.ItemsSource = result;

            StatusText.Text =
                $"搜尋完成，共找到 {result.Count} 筆資料。";
        }

        // 顯示全部
        private void ShowAll_Click(object sender, RoutedEventArgs e)
        {
            SearchBox.Clear();

            AirDataGrid.ItemsSource = allData;

            StatusText.Text =
                $"目前顯示全部 {allData.Count} 筆資料。";
        }

        // 手動重新整理
        private async void Refresh_Click(object sender, RoutedEventArgs e)
        {
            await LoadData();
        }

        // 匯出選取的資料
        private void Export_Click(object sender, RoutedEventArgs e)
        {
            var selected =
                AirDataGrid.SelectedItems
                .Cast<AirQuality>()
                .ToList();

            if (selected.Count == 0)
            {
                MessageBox.Show(
                    "請先在表格中選取要存檔的資料！",
                    "提醒",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);

                return;
            }

            SaveFileDialog dialog = new SaveFileDialog
            {
                Title = "匯出空氣品質資料",
                Filter = "CSV 檔案 (*.csv)|*.csv",
                FileName = "AirQuality_" +
                    DateTime.Now.ToString("yyyyMMdd_HHmmss") +
                    ".csv"
            };

            if (dialog.ShowDialog() == true)
            {
                StringBuilder csv = new StringBuilder();

                csv.AppendLine(
                    "測站名稱,縣市,AQI,空氣品質,PM2.5,PM10,主要污染物,發布時間");

                foreach (var item in selected)
                {
                    csv.AppendLine(string.Join(",",
                        CsvEscape(item.SiteName),
                        CsvEscape(item.County),
                        CsvEscape(item.AQI),
                        CsvEscape(item.Status),
                        CsvEscape(item.PM25),
                        CsvEscape(item.PM10),
                        CsvEscape(item.Pollutant),
                        CsvEscape(item.PublishTime)
                    ));
                }

                File.WriteAllText(
                    dialog.FileName,
                    csv.ToString(),
                    new UTF8Encoding(true));

                MessageBox.Show(
                    $"成功匯出 {selected.Count} 筆資料！\n\n" +
                    dialog.FileName,
                    "匯出成功",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
            }
        }

        // CSV 欄位跳脫，避免逗號及引號造成格式錯誤
        private static string CsvEscape(string? value)
        {
            string text = value ?? "";

            return "\"" + text.Replace("\"", "\"\"") + "\"";
        }

        protected override void OnClosed(EventArgs e)
        {
            timer?.Stop();
            base.OnClosed(e);
        }
    }

    // 空氣品質資料模型
    public class AirQuality
    {
        [JsonPropertyName("sitename")]
        public string SiteName { get; set; } = "";

        [JsonPropertyName("county")]
        public string County { get; set; } = "";

        [JsonPropertyName("aqi")]
        public string AQI { get; set; } = "";

        [JsonPropertyName("status")]
        public string Status { get; set; } = "";

        [JsonPropertyName("pm2.5")]
        public string PM25 { get; set; } = "";

        [JsonPropertyName("pm10")]
        public string PM10 { get; set; } = "";

        [JsonPropertyName("pollutant")]
        public string Pollutant { get; set; } = "";

        [JsonPropertyName("publishtime")]
        public string PublishTime { get; set; } = "";

        public double AQIValue
        {
            get
            {
                return double.TryParse(
                    AQI,
                    NumberStyles.Any,
                    CultureInfo.InvariantCulture,
                    out double value)
                    ? value : -1;
            }
        }
    }
}
