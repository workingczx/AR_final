using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using UnityEngine;

// Small, schema-specific reader: validates member depth and type before constructing data.
// Unity JsonUtility alone cannot distinguish a missing bool/float from false/zero.
internal static class CalibrationJson
{
    [Serializable] sealed class StringValue { public string value; }

    public static PhysicalCalibration Read(string json)
    {
        var root = Object(json,"schemaVersion","units","synthetic","patientToWorld","trackerToTip","scope","provenance");
        if (root["schemaVersion"] != "1") throw new InvalidDataException("Expected calibration schemaVersion 1.");
        string marker = root["synthetic"];
        if (marker != "true" && marker != "false") throw new InvalidDataException("synthetic must be an explicit JSON boolean.");
        var dimensions = Object(root["scope"],"shaftLengthM","radiusM","cameraOffsetM","horizontalFovDeg");
        return new PhysicalCalibration {
            schemaVersion = 1, units = String(root["units"]), synthetic = marker == "true",
            patientToWorld = Pose(root["patientToWorld"]), trackerToTip = Pose(root["trackerToTip"]),
            scope = new ScopeDimensions {
                shaftLengthM = Number(dimensions["shaftLengthM"]), radiusM = Number(dimensions["radiusM"]),
                cameraOffsetM = Number(dimensions["cameraOffsetM"]), horizontalFovDeg = Number(dimensions["horizontalFovDeg"])
            }, provenance = String(root["provenance"])
        };
    }

    static CalibrationPose Pose(string value)
    {
        var members = Object(value,"position","rotationXyzw");
        return new CalibrationPose {position = Numbers(members["position"],3),rotationXyzw = Numbers(members["rotationXyzw"],4)};
    }

    static float Number(string value)
    {
        if (!Regex.IsMatch(value,@"\A-?(?:0|[1-9][0-9]*)(?:\.[0-9]+)?(?:[eE][+-]?[0-9]+)?\z") ||
            !float.TryParse(value,NumberStyles.Float,CultureInfo.InvariantCulture,out float result) || !PhysicalCalibration.Finite(result))
            throw new InvalidDataException("Expected a finite JSON number.");
        return result;
    }

    static float[] Numbers(string value, int count)
    {
        if (value.Length < 2 || value[0] != '[' || value[value.Length-1] != ']') throw new InvalidDataException("Expected a numeric array.");
        string[] parts = value.Substring(1,value.Length-2).Split(',');
        if (parts.Length != count) throw new InvalidDataException("Incorrect calibration array length.");
        var numbers = new float[count];
        for (int i = 0; i < count; i++) numbers[i] = Number(parts[i].Trim());
        return numbers;
    }

    static string String(string value)
    {
        int index = 0;
        Quoted(value,ref index);
        if (index != value.Length) throw new InvalidDataException("Expected a JSON string.");
        try { return JsonUtility.FromJson<StringValue>("{\"value\":" + value + "}").value; }
        catch (ArgumentException error) { throw new InvalidDataException("Invalid JSON string.",error); }
    }

    static Dictionary<string,string> Object(string json, params string[] required)
    {
        if (string.IsNullOrWhiteSpace(json)) throw new InvalidDataException("Empty calibration object.");
        json = json.Trim();
        int index = 0;
        if (json[index++] != '{') throw new InvalidDataException("Expected a calibration object.");
        var members = new Dictionary<string,string>(StringComparer.Ordinal);
        Skip(json,ref index);
        if (index < json.Length && json[index] == '}') index++;
        else while (true)
        {
            Skip(json,ref index);
            int keyStart = index;
            Quoted(json,ref index);
            string key = String(json.Substring(keyStart,index-keyStart));
            Skip(json,ref index);
            if (index >= json.Length || json[index++] != ':') throw new InvalidDataException("Missing JSON colon.");
            Skip(json,ref index);
            int valueStart = index;
            var brackets = new Stack<char>();
            while (index < json.Length)
            {
                char c = json[index];
                if (c == '"') { Quoted(json,ref index); continue; }
                if (brackets.Count == 0 && (c == ',' || c == '}')) break;
                if (c == '{' || c == '[') brackets.Push(c);
                else if (c == '}' || c == ']')
                {
                    if (brackets.Count == 0 || brackets.Pop() != (c == '}' ? '{' : '[')) throw new InvalidDataException("Mismatched JSON brackets.");
                }
                index++;
            }
            string value = json.Substring(valueStart,index-valueStart).Trim();
            if (value.Length == 0 || brackets.Count != 0 || members.ContainsKey(key)) throw new InvalidDataException("Missing value or duplicate calibration member: " + key);
            members.Add(key,value);
            if (index >= json.Length) throw new InvalidDataException("Unterminated calibration object.");
            char separator = json[index++];
            if (separator == '}') break;
        }
        Skip(json,ref index);
        if (index != json.Length || members.Count != required.Length) throw new InvalidDataException("Unexpected or missing calibration members.");
        foreach (string key in required) if (!members.ContainsKey(key)) throw new InvalidDataException("Missing calibration member: " + key);
        return members;
    }

    static void Skip(string json, ref int index)
    {
        while (index < json.Length && (json[index] == ' ' || json[index] == '\r' || json[index] == '\n' || json[index] == '\t')) index++;
    }

    static void Quoted(string json, ref int index)
    {
        if (index >= json.Length || json[index++] != '"') throw new InvalidDataException("Expected a quoted JSON string.");
        while (index < json.Length)
        {
            char c = json[index++];
            if (c == '"') return;
            if (c < ' ') throw new InvalidDataException("Control character in JSON string.");
            if (c != '\\') continue;
            if (index >= json.Length) break;
            char escaped = json[index++];
            if (escaped == 'u')
            {
                for (int digit = 0; digit < 4; digit++)
                    if (index >= json.Length || !Uri.IsHexDigit(json[index++])) throw new InvalidDataException("Invalid Unicode JSON escape.");
            }
            else if ("\"\\/bfnrt".IndexOf(escaped) < 0) throw new InvalidDataException("Invalid JSON escape.");
        }
        throw new InvalidDataException("Unterminated JSON string.");
    }
}
