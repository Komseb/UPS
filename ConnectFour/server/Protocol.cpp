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
    std::string val = get(key);
    if (val.empty()) return default_val;
    try {
        return std::stoi(val);
    } catch (...) {
        return default_val;
    }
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
    if (cmd.empty() || cmd.find(':') != std::string::npos) {
        error_reason = "Invalid command name: " + parts[0];
        return false;
    }
    out_msg.command = cmd;

    // Následující části jsou parametry ve formátu KLIC:HODNOTA
    for (size_t i = 1; i < parts.size(); ++i) {
        const std::string& part = parts[i];
        if (part.empty()) continue;

        size_t colon_pos = part.find(':');
        if (colon_pos == std::string::npos || colon_pos == 0) {
            error_reason = "Malformed parameter token: " + part;
            return false;
        }

        std::string key = toUpper(part.substr(0, colon_pos));
        std::string val = (colon_pos + 1 < part.length()) ? part.substr(colon_pos + 1) : "";

        if (key == "MSGID") {
            try {
                out_msg.message_id = std::stoi(val);
            } catch (...) {
                error_reason = "Invalid integer in MSGID: " + val;
                return false;
            }
        } else {
            out_msg.parameters[key] = val;
        }
    }

    return true;
}
