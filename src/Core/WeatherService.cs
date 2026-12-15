using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;

namespace UltimateAlarm.Core
{
    public sealed class WeatherSnapshot
    {
        public bool HasData { get; set; }
        public double TemperatureC { get; set; }
        public int WeatherCode { get; set; }
        public bool IsDay { get; set; }
        public string CityName { get; set; }
        public string ConditionText { get; set; }
        public double Latitude { get; set; }
        public double Longitude { get; set; }
        public DateTime FetchedUtc { get; set; }
        public string Error { get; set; }

        public string FormatTemperature(string unit)
        {
            if (string.Equals(unit, "F", StringComparison.OrdinalIgnoreCase))
            {
                int f = (int)Math.Round(TemperatureC * 9.0 / 5.0 + 32.0);
                return f.ToString(CultureInfo.InvariantCulture) + "\u00B0F";
            }
            int c = (int)Math.Round(TemperatureC);
            return c.ToString(CultureInfo.InvariantCulture) + "\u00B0C";
        }
    }

    public static class WeatherService
    {
        [DataContract]
        private sealed class IpWhoResponse
        {
            [DataMember(Name = "success")]
            public bool Success { get; set; }

            [DataMember(Name = "latitude")]
            public double Latitude { get; set; }

            [DataMember(Name = "longitude")]
            public double Longitude { get; set; }

            [DataMember(Name = "city")]
            public string City { get; set; }
        }

        [DataContract]
        private sealed class GeoJsResponse
        {
            [DataMember(Name = "latitude")]
            public string Latitude { get; set; }

            [DataMember(Name = "longitude")]
            public string Longitude { get; set; }

            [DataMember(Name = "city")]
            public string City { get; set; }
        }

        [DataContract]
        private sealed class OpenMeteoGeoResult
        {
            [DataMember(Name = "name")]
            public string Name { get; set; }

            [DataMember(Name = "latitude")]
            public double Latitude { get; set; }

            [DataMember(Name = "longitude")]
            public double Longitude { get; set; }
        }

        [DataContract]
        private sealed class OpenMeteoGeoResponse
        {
            [DataMember(Name = "results")]
            public List<OpenMeteoGeoResult> Results { get; set; }
        }

        [DataContract]
        private sealed class OpenMeteoCurrentWeather
        {
            [DataMember(Name = "temperature")]
            public double Temperature { get; set; }

            [DataMember(Name = "weathercode")]
            public int WeatherCode { get; set; }

            [DataMember(Name = "is_day")]
            public int IsDay { get; set; }
        }

        [DataContract]
        private sealed class OpenMeteoForecastResponse
        {
            [DataMember(Name = "current_weather")]
            public OpenMeteoCurrentWeather CurrentWeather { get; set; }
        }

        public static WeatherSnapshot FetchCurrentWeather(string cityOverride, double cachedLat, double cachedLon, string cachedCity, bool forceGeolocate)
        {
            WeatherSnapshot fail = new WeatherSnapshot
            {
                HasData = false,
                IsDay = true,
                CityName = cachedCity ?? "",
                ConditionText = "Unavailable",
                Latitude = cachedLat,
                Longitude = cachedLon,
                Error = ""
            };

            try
            {
                EnsureTls12();

                double lat = cachedLat;
                double lon = cachedLon;
                string resolvedCity = cachedCity ?? "";
                bool hasCoords = Math.Abs(lat) > 0.0001 || Math.Abs(lon) > 0.0001;

                string trimmedCity = SanitizeCityInput(cityOverride);
                if (!string.IsNullOrEmpty(trimmedCity))
                {
                    string geoErr;
                    if (!TryGeocodeCity(trimmedCity, out lat, out lon, out resolvedCity, out geoErr))
                    {
                        fail.Error = geoErr;
                        return fail;
                    }
                    hasCoords = true;
                }
                else if (forceGeolocate || !hasCoords)
                {
                    string ipErr;
                    if (TryResolveIpLocation(out lat, out lon, out resolvedCity, out ipErr))
                    {
                        hasCoords = true;
                    }
                    else if (!hasCoords)
                    {
                        fail.Error = ipErr;
                        return fail;
                    }
                }

                if (!hasCoords)
                {
                    fail.Error = "Location unavailable.";
                    return fail;
                }

                string forecastUrl = string.Format(
                    CultureInfo.InvariantCulture,
                    "https://api.open-meteo.com/v1/forecast?latitude={0:0.####}&longitude={1:0.####}&current_weather=true",
                    lat, lon);

                string json;
                string httpErr;
                if (!TryHttpGet(forecastUrl, 4500, out json, out httpErr))
                {
                    fail.Latitude = lat;
                    fail.Longitude = lon;
                    fail.CityName = resolvedCity;
                    fail.Error = httpErr;
                    return fail;
                }

                OpenMeteoForecastResponse forecast = DeserializeJson<OpenMeteoForecastResponse>(json);
                if (forecast == null || forecast.CurrentWeather == null)
                {
                    fail.Latitude = lat;
                    fail.Longitude = lon;
                    fail.CityName = resolvedCity;
                    fail.Error = "Invalid weather payload.";
                    return fail;
                }

                WeatherSnapshot ok = new WeatherSnapshot();
                ok.HasData = true;
                ok.TemperatureC = forecast.CurrentWeather.Temperature;
                ok.WeatherCode = forecast.CurrentWeather.WeatherCode;
                ok.IsDay = forecast.CurrentWeather.IsDay != 0;
                ok.CityName = resolvedCity;
                ok.ConditionText = DescribeWmoCode(ok.WeatherCode);
                ok.Latitude = lat;
                ok.Longitude = lon;
                ok.FetchedUtc = DateTime.UtcNow;
                ok.Error = "";
                return ok;
            }
            catch (Exception ex)
            {
                fail.Error = ex.Message;
                return fail;
            }
        }

        public static string DescribeWmoCode(int code)
        {
            if (code == 0) return "Clear";
            if (code == 1) return "Mostly Clear";
            if (code == 2) return "Partly Cloudy";
            if (code == 3) return "Overcast";
            if (code == 45 || code == 48) return "Fog";
            if (code >= 51 && code <= 57) return "Drizzle";
            if (code >= 61 && code <= 67) return "Rain";
            if (code >= 71 && code <= 77) return "Snow";
            if (code >= 80 && code <= 82) return "Showers";
            if (code == 85 || code == 86) return "Snow Showers";
            if (code >= 95 && code <= 99) return "Thunderstorm";
            return "Cloudy";
        }

        private static bool TryGeocodeCity(string city, out double lat, out double lon, out string resolvedCity, out string error)
        {
            lat = 0.0;
            lon = 0.0;
            resolvedCity = city;
            error = "";

            string encoded = Uri.EscapeDataString(city);
            string url = "https://geocoding-api.open-meteo.com/v1/search?name=" + encoded + "&count=1&language=en&format=json";
            string json;
            if (!TryHttpGet(url, 4500, out json, out error))
            {
                return false;
            }
            OpenMeteoGeoResponse resp = DeserializeJson<OpenMeteoGeoResponse>(json);
            if (resp == null || resp.Results == null || resp.Results.Count == 0)
            {
                error = "City not found: " + city;
                return false;
            }
            OpenMeteoGeoResult first = resp.Results[0];
            lat = first.Latitude;
            lon = first.Longitude;
            resolvedCity = string.IsNullOrEmpty(first.Name) ? city : first.Name;
            return true;
        }

        private static bool TryResolveIpLocation(out double lat, out double lon, out string city, out string error)
        {
            lat = 0.0;
            lon = 0.0;
            city = "";
            error = "";

            string json;
            if (TryHttpGet("https://ipwho.is/", 4500, out json, out error))
            {
                try
                {
                    IpWhoResponse r = DeserializeJson<IpWhoResponse>(json);
                    if (r != null && r.Success && (Math.Abs(r.Latitude) > 0.0001 || Math.Abs(r.Longitude) > 0.0001))
                    {
                        lat = r.Latitude;
                        lon = r.Longitude;
                        city = r.City ?? "";
                        return true;
                    }
                }
                catch { }
            }

            string geoJson;
            string geoErr;
            if (TryHttpGet("https://get.geojs.io/v1/ip/geo.json", 4500, out geoJson, out geoErr))
            {
                try
                {
                    GeoJsResponse g = DeserializeJson<GeoJsResponse>(geoJson);
                    double parsedLat;
                    double parsedLon;
                    if (g != null &&
                        double.TryParse(g.Latitude, NumberStyles.Float, CultureInfo.InvariantCulture, out parsedLat) &&
                        double.TryParse(g.Longitude, NumberStyles.Float, CultureInfo.InvariantCulture, out parsedLon))
                    {
                        lat = parsedLat;
                        lon = parsedLon;
                        city = g.City ?? "";
                        return true;
                    }
                }
                catch { }
            }

            if (string.IsNullOrEmpty(error))
            {
                error = "Could not determine location automatically.";
            }
            return false;
        }

        private const int MaxResponseBytes = 65536;

        private static string SanitizeCityInput(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return "";
            StringBuilder sb = new StringBuilder();
            string trimmed = raw.Trim();
            for (int i = 0; i < trimmed.Length && sb.Length < 64; i++)
            {
                char ch = trimmed[i];
                if ((ch >= 'A' && ch <= 'Z') ||
                    (ch >= 'a' && ch <= 'z') ||
                    (ch >= '0' && ch <= '9') ||
                    ch == ' ' || ch == ',' || ch == '.' || ch == '-' || ch == '\'')
                {
                    sb.Append(ch);
                }
            }
            return sb.ToString().Trim();
        }

        private static bool IsAllowedHttpsEndpoint(string url)
        {
            Uri uri;
            if (!Uri.TryCreate(url, UriKind.Absolute, out uri)) return false;
            if (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)) return false;
            string host = (uri.Host ?? "").ToLowerInvariant();
            return host == "api.open-meteo.com" ||
                   host == "geocoding-api.open-meteo.com" ||
                   host == "ipwho.is" ||
                   host == "get.geojs.io";
        }

        private static bool TryHttpGet(string url, int timeoutMs, out string body, out string error)
        {
            body = null;
            error = "";
            try
            {
                if (!IsAllowedHttpsEndpoint(url))
                {
                    error = "Blocked disallowed weather endpoint.";
                    return false;
                }

                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
                req.Method = "GET";
                req.Timeout = timeoutMs;
                req.ReadWriteTimeout = timeoutMs;
                req.AllowAutoRedirect = false;
                req.UserAgent = "UltimateAlarm/1.2";
                req.KeepAlive = false;
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                using (Stream st = resp.GetResponseStream())
                {
                    if (st == null)
                    {
                        error = "Empty HTTP response.";
                        return false;
                    }
                    byte[] buf = new byte[4096];
                    using (MemoryStream ms = new MemoryStream())
                    {
                        int total = 0;
                        while (true)
                        {
                            int toRead = Math.Min(buf.Length, MaxResponseBytes - total);
                            if (toRead <= 0) break;
                            int n = st.Read(buf, 0, toRead);
                            if (n <= 0) break;
                            ms.Write(buf, 0, n);
                            total += n;
                        }
                        body = Encoding.UTF8.GetString(ms.ToArray());
                        return !string.IsNullOrEmpty(body);
                    }
                }
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

        private static T DeserializeJson<T>(string json)
        {
            DataContractJsonSerializer ser = new DataContractJsonSerializer(typeof(T));
            byte[] bytes = Encoding.UTF8.GetBytes(json);
            using (MemoryStream ms = new MemoryStream(bytes))
            {
                return (T)ser.ReadObject(ms);
            }
        }

        private static void EnsureTls12()
        {
            try
            {
                ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072;
            }
            catch { }
        }
    }
}
