#include "Protocol.hpp"
#include <sstream>
#include <algorithm>
#include <cctype>
#include <vector>

namespace {
    std::string trim(const std::string& str) {
        size_t first = str.find_first_not_of(" \t\r\n");
        if (first == std::string::npos) return "";
        size_t last = str.find_last_not_of(" \t\r\n");
        return str.substr(first, (last - first + 1));
    }

    std::string toUpper(std::string str) {
        std::transform(str.begin(), str.end(), str.begin(), [](unsigned char c) {
            return std::toupper(c);
        });
        return str;
    }

    bool parseStrictInt(const std::string& val, int& out_val) {
        if (val.empty()) return false;
        try {
            size_t idx = 0;
            int parsed = std::stoi(val, &idx);
            if (idx != val.size()) return false;
            out_val = parsed;
            return true;
        } catch (...) {
            return false;
        }
    }

    bool isValidCommandName(const std::string& cmd) {
        if (cmd.empty()) return false;
        for (unsigned char c : cmd) {
            if (!((c >= 'A' && c <= 'Z') || c == '_')) return false;
        }
        return true;
    }

    bool isValidKeyName(const std::string& key) {
        if (key.empty()) return false;
        for (unsigned char c : key) {
            if (!((c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '_')) return false;
        }
        return true;
    }
}

Message::Message() : command(""), message_id(-1) {}

Message::Message(const std::string& cmd, int msg_id) 
    : command(toUpper(trim(cmd))), message_id(msg_id) {}

void Message::set(const std::string& key, const std::string& value) {
    parameters[toUpper(trim(key))] = trim(value);
}

void Message::set(const std::string& key, int value) {
    parameters[toUpper(trim(key))] = std::to_string(value);
}

std::string Message::get(const std::string& key, const std::string& default_val) const {
    auto it = parameters.find(toUpper(trim(key)));
    if (it != parameters.end()) {
        return it->second;
    }
    return default_val;
}

int Message::getInt(const std::string& key, int default_val) const {
    int parsed = 0;
    if (tryGetInt(key, parsed)) {
        return parsed;
    }
    return default_val;
}

bool Message::tryGetInt(const std::string& key, int& out_val) const {
    std::string val = get(key);
    return parseStrictInt(val, out_val);
}

bool Message::has(const std::string& key) const {
    return parameters.find(toUpper(trim(key))) != parameters.end();
}

std::string Message::serialize() const {
    std::ostringstream ss;
    ss << command;

    if (message_id >= 0) {
        ss << "|MSGID:" << message_id;
    }

    for (const auto& kv : parameters) {
        if (kv.first == "MSGID") continue;
        ss << "|" << kv.first << ":" << kv.second;
    }

    ss << "\n";
    return ss.str();
}

bool Message::parse(const std::string& raw, Message& out_msg, std::string& error_reason) {
    out_msg = Message();

    std::string trimmed = trim(raw);
    if (trimmed.empty()) {
        error_reason = "Empty message";
        return false;
    }

    for (unsigned char c : trimmed) {
        if (c < 32 || c == 127) {
            error_reason = "Message contains invalid control characters";
            return false;
        }
    }

    if (trimmed.back() == '|') {
        error_reason = "Empty trailing parameter segment";
        return false;
    }

    std::vector<std::string> parts;
    std::stringstream ss(trimmed);
    std::string item;

    while (std::getline(ss, item, '|')) {
        parts.push_back(trim(item));
    }

    if (parts.empty()) {
        error_reason = "No message parts found";
        return false;
    }

    //první část je název příkazu
    std::string cmd = toUpper(parts[0]);
    if (!isValidCommandName(cmd)) {
        error_reason = "Invalid command name";
        return false;
    }
    out_msg.command = cmd;

    bool has_msg_id = false;

    // Následující části jsou parametry ve formátu KLIC:HODNOTA
    for (size_t i = 1; i < parts.size(); ++i) {
        const std::string& part = parts[i];
        if (part.empty()) {
            error_reason = "Empty parameter segment";
            return false;
        }

        size_t colon_pos = part.find(':');
        if (colon_pos == std::string::npos || colon_pos == 0) {
            error_reason = "Malformed parameter token";
            return false;
        }

        std::string key = toUpper(trim(part.substr(0, colon_pos)));
        if (!isValidKeyName(key)) {
            error_reason = "Invalid parameter key";
            return false;
        }

        std::string val = (colon_pos + 1 < part.length()) ? trim(part.substr(colon_pos + 1)) : "";

        if (key == "MSGID") {
            if (has_msg_id) {
                error_reason = "Duplicate MSGID parameter";
                return false;
            }
            int parsed_id = -1;
            if (!parseStrictInt(val, parsed_id) || parsed_id < 0) {
                error_reason = "Invalid integer in MSGID";
                return false;
            }
            out_msg.message_id = parsed_id;
            has_msg_id = true;
        } else {
            if (out_msg.parameters.find(key) != out_msg.parameters.end()) {
                error_reason = "Duplicate parameter key: " + key;
                return false;
            }
            out_msg.parameters[key] = val;
        }
    }

    return true;
}
